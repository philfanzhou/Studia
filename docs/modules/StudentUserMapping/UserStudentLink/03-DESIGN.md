# UserStudentLink — 设计说明 (DESIGN)

## 本功能在项目中的目录与文件结构

```
src/services/ruoyu.student/
├── src/
│   ├── Domain/
│   │   ├── Models/
│   │   │   └── StudentUserMappingModel.cs          # 用户学生关联领域模型
│   │   ├── Services/
│   │   │   └── StudentUserMappingDomainService.cs   # 领域服务 (核心逻辑)
│   │   └── Repositories/
│   │       └── IStudentUserMappingRepository.cs     # 仓储接口
│   ├── Database/
│   │   ├── Entities/
│   │   │   └── StudentUserMappingEntity.cs          # EF Core 实体
│   │   └── Repositories/
│   │       └── StudentUserMappingRepository.cs      # 仓储实现 (EF Core + PostgreSQL)
│   └── Service/
│       └── StudentManagementGrpcServiceImpl.cs      # gRPC 服务入口
├── test/
│   └── Services/
│       └── StudentUserMappingDomainServiceTests.cs  # 单元测试
└── docs/modules/StudentUserMapping/UserStudentLink/         # 本文档所在目录
    ├── 01-FEATURE.md
    ├── 02-SPEC.md
    ├── 03-DESIGN.md
    ├── 04-TASKS.md
    ├── 05-TESTS.md
    └── 06-CONVENTIONS.md
```

本功能依赖 `student_user_mapping` 表，完整字段定义、索引和约束见 [database/tables/student_user_mapping.md](../../../database/tables/student_user_mapping.md)。

关键依赖项：

- 表：`student_user_mapping`
- 核心字段：`student_id`、`user_id`、`is_default`
- 关键索引：`(student_id, user_id)` 复合主键、`user_id` 用于按用户查询关联学生
- 外键：`student_id` → `student_profile(id)` ON DELETE CASCADE
- 事务边界：映射变更与默认学生切换在同一 `SaveChangesAsync` 中提交

## 关键接口签名和数据结构定义

### 领域模型

```csharp
// src/Domain/Models/StudentUserMappingModel.cs
public class StudentUserMappingModel
{
    public Guid StudentId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
}
```

### 领域服务方法签名

```csharp
// src/Domain/Services/StudentUserMappingDomainService.cs

// 关联用户到学生（幂等：已存在返回 true，学生不存在返回 false）
public async Task<bool> LinkUserAsync(Guid studentId, string userId);

// 解除用户与学生的关联（至少保留1个关联，否则返回 false）
public async Task<bool> UnlinkUserAsync(Guid studentId, string userId);

// 查询学生下的所有关联用户ID列表
public async Task<List<string>> GetUserIdsByStudentIdAsync(Guid studentId);

// 查询用户下的所有关联学生列表（含每个学生的全部关联用户ID及默认标记）
public async Task<List<StudentProfileModel>> GetStudentsByUserIdAsync(string userId);

// 设置用户的默认学生（自动清除该用户之前的默认标记）
public async Task<bool> SetDefaultStudentAsync(Guid studentId, string userId);
```

### 仓储接口

```csharp
// src/Domain/Repositories/IStudentUserMappingRepository.cs
public interface IStudentUserMappingRepository
{
    Task AddAsync(StudentUserMappingModel model);
    Task AddRangeAsync(List<StudentUserMappingModel> models);
    Task<bool> DeleteAsync(Guid studentId, string userId);
    Task<List<StudentUserMappingModel>> GetByStudentIdAsync(Guid studentId);
    Task<List<StudentUserMappingModel>> GetByUserIdAsync(string userId);
    Task<bool> ExistsAsync(Guid studentId, string userId);
    Task<int> CountByStudentIdAsync(Guid studentId);
    Task DeleteByStudentIdAsync(Guid studentId);
    Task SetDefaultAsync(Guid studentId, string userId);
    Task ClearDefaultByUserIdAsync(string userId);
}
```

### 注入的外部依赖

```csharp
// 构造函数签名
public StudentUserMappingDomainService(
    IStudentUserMappingRepository mappingRepository,
    IStudentProfileRepository profileRepository,
    IUnitOfWork unitOfWork)
```

- `IStudentUserMappingRepository`：本功能主表仓储
- `IStudentProfileRepository`：学生档案仓储，提供 `GetByIdAsync` 用于验证学生存在性及查询学生详情
- `IUnitOfWork`：事务控制，提供 `SaveChangesAsync`

## 数据流描述（步骤序列）

### 关联流程 (`LinkUserAsync`)

1. 调用 `_profileRepository.GetByIdAsync(studentId)` 验证学生存在；不存在 → 返回 `false`。
2. 调用 `_mappingRepository.ExistsAsync(studentId, userId)` 检查关联是否已存在；已存在 → 幂等返回 `true`。
3. 创建 `StudentUserMappingModel { StudentId, UserId }` 并调用 `_mappingRepository.AddAsync`。
4. 调用 `_unitOfWork.SaveChangesAsync` 提交事务。
5. 返回 `true`。

### 解除关联流程 (`UnlinkUserAsync`)

1. 调用 `_profileRepository.GetByIdAsync(studentId)` 验证学生存在；不存在 → 返回 `false`。
2. 调用 `_mappingRepository.ExistsAsync(studentId, userId)` 检查关联是否存在；不存在 → 返回 `false`。
3. 调用 `_mappingRepository.CountByStudentIdAsync(studentId)` 获取关联数量；若 `count <= 1` → 返回 `false`（防止孤儿记录）。
4. 调用 `_mappingRepository.DeleteAsync(studentId, userId)` 删除关联。
5. 调用 `_unitOfWork.SaveChangesAsync` 提交事务。
6. 返回 `true`。

### 查询用户下的学生列表 (`GetStudentsByUserIdAsync`)

1. 调用 `_mappingRepository.GetByUserIdAsync(userId)` 获取该用户的所有映射（按 `IsDefault` 降序排列）。
2. 遍历每个映射：
   - 调用 `_profileRepository.GetByIdAsync(mapping.StudentId)` 获取学生档案。
   - 调用 `_mappingRepository.GetByStudentIdAsync(mapping.StudentId)` 获取该学生的所有关联用户ID。
   - 设置 `profile.UserIds` 和 `profile.IsDefault`。
3. 返回学生档案列表。

### 设置默认学生 (`SetDefaultStudentAsync`)

1. 调用 `_mappingRepository.ExistsAsync(studentId, userId)` 检查关联是否存在；不存在 → 返回 `false`。
2. 调用 `_mappingRepository.ClearDefaultByUserIdAsync(userId)` 清除该用户之前的默认标记。
3. 调用 `_mappingRepository.SetDefaultAsync(studentId, userId)` 设置新默认。
4. 调用 `_unitOfWork.SaveChangesAsync` 提交事务。
5. 返回 `true`。

## 错误处理策略

- **参数校验**：在 gRPC 服务层前置判空与格式校验（如 `Guid.TryParse`），领域服务层依赖仓储的存在性检查。
- **业务规则保护**：解除关联时至少保留一个用户关联，由 `CountByStudentIdAsync` 前置检查。
- **幂等设计**：`LinkUserAsync` 对已存在的关联幂等返回 `true`；`UnlinkUserAsync` 对不存在的关联返回 `false`。
- **事务保护**：所有写操作通过 `IUnitOfWork.SaveChangesAsync` 一次性提交。

## 依赖的外部模块接口

| 接口 | 提供能力 | 所在模块 |
| --- | --- | --- |
| `IStudentUserMappingRepository` | 关联 CRUD、存在性检查、计数、默认标记管理 | `Ruoyu.Study.Student.Domain.Repositories` |
| `IStudentProfileRepository` | 学生档案查询 `GetByIdAsync` | `Ruoyu.Study.Student.Domain.Repositories` |
| `IUnitOfWork` | 事务提交 `SaveChangesAsync` | `Ruoyu.Study.Student.Domain` |

## 可测试性设计

- **依赖注入接口化**：`IStudentUserMappingRepository`、`IStudentProfileRepository`、`IUnitOfWork` 全部通过构造函数注入，可被 Moq 替换。
- **纯逻辑判断**：所有业务规则（存在性、计数、幂等）均为布尔判断，易于验证。
- **失败路径可触发**：Moq 可精确模拟学生不存在、关联不存在、计数为 1 等场景。
