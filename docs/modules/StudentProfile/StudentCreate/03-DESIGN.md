# StudentCreate — 设计说明 (DESIGN)

## 本功能在项目中的目录与文件结构

```
src/services/ruoyu.student/
├── src/
│   ├── Domain/
│   │   ├── Models/
│   │   │   ├── StudentProfileModel.cs          # 学生档案领域模型
│   │   │   ├── StudentUserMappingModel.cs      # 学生-用户关联模型
│   │   │   └── Grade.cs                        # 年级枚举
│   │   ├── Services/
│   │   │   └── StudentProfileDomainService.cs  # 领域服务 (CreateAsync)
│   │   └── Repositories/
│   │       ├── IStudentProfileRepository.cs    # 学生档案仓储接口
│   │       └── IStudentUserMappingRepository.cs # 学生-用户关联仓储接口
│   ├── Database/
│   │   ├── Entities/
│   │   │   └── StudentProfileEntity.cs         # EF Core 实体
│   │   └── Repositories/
│   │       ├── StudentProfileRepository.cs     # 学生档案仓储实现
│   │       └── StudentUserMappingRepository.cs # 学生-用户关联仓储实现
│   ├── Service/
│   │   └── StudentManagementGrpcServiceImpl.cs # gRPC 实现 (CreateStudent)
│   └── Contract/Protos/
│       └── student.proto                       # gRPC 契约定义
├── test/
│   └── Services/
│       └── StudentProfileDomainServiceTests.cs # 单元测试
└── docs/modules/StudentProfile/StudentCreate/          # 本文档所在目录
    ├── 01-FEATURE.md
    ├── 02-SPEC.md
    ├── 03-DESIGN.md
    ├── 04-TASKS.md
    ├── 05-TESTS.md
    └── 06-CONVENTIONS.md
```

本功能依赖 `student_profile` 和 `student_user_mapping` 表，完整字段定义、索引和约束见 [database/tables/student_profile.md](../../../database/tables/student_profile.md) 和 [database/tables/student_user_mapping.md](../../../database/tables/student_user_mapping.md)。

关键依赖项：

- 表：`student_profile`、`student_user_mapping`
- 核心字段（student_profile）：`name`、`grade`、`updated_at`
- 核心字段（student_user_mapping）：`student_id`、`user_id`、`is_default`
- 关键索引：`student_profile.name` 用于姓名查询、`student_user_mapping.user_id` 用于按用户查询关联学生
- 外键：`student_user_mapping.student_id` → `student_profile(id)` ON DELETE CASCADE
- 事务边界：学生档案创建与用户映射创建在同一 `SaveChangesAsync` 中提交

## 关键接口签名和数据结构定义

### 领域模型

```csharp
// src/Domain/Models/StudentProfileModel.cs
public class StudentProfileModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public Grade Grade { get; set; } = Grade.Unspecified;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; }
    public List<string> UserIds { get; set; } = new();
    public bool IsDefault { get; set; }
}

// src/Domain/Models/StudentUserMappingModel.cs
public class StudentUserMappingModel
{
    public Guid StudentId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
}

// src/Domain/Models/Grade.cs
public enum Grade
{
    Unspecified = 0,
    Primary1 = 1,   // 小学一年级
    Primary2 = 2,
    Primary3 = 3,
    Primary4 = 4,
    Primary5 = 5,
    Primary6 = 6,
    Middle1 = 7,    // 初中一年级
    Middle2 = 8,
    Middle3 = 9,
    High1 = 10,     // 高中一年级
    High2 = 11,
    High3 = 12
}
```

### 领域服务方法签名

```csharp
// src/Domain/Services/StudentProfileDomainService.cs
public async Task<StudentProfileModel> CreateAsync(string name, Grade grade, List<string> userIds)
```

### gRPC 接口

```protobuf
// src/Contract/Protos/student.proto
rpc CreateStudent(CreateStudentRequest) returns (StudentDto);

message CreateStudentRequest {
  string name = 1;
  Grade grade = 2;
  repeated string identity_account_ids = 3;
}

message StudentDto {
  string id = 1;
  string name = 2;
  Grade grade = 3;
  repeated string identity_account_ids = 4;
  int64 created_at = 5;
  int64 updated_at = 6;
  bool is_default = 7;
}
```

### 仓储接口

```csharp
// src/Domain/Repositories/IStudentProfileRepository.cs
public interface IStudentProfileRepository
{
    Task AddAsync(StudentProfileModel model);
    // ... 其他方法
}

// src/Domain/Repositories/IStudentUserMappingRepository.cs
public interface IStudentUserMappingRepository
{
    Task AddRangeAsync(List<StudentUserMappingModel> models);
    // ... 其他方法
}
```

### 注入的外部依赖

```csharp
// 构造函数签名
public StudentProfileDomainService(
    IStudentProfileRepository repository,
    IStudentUserMappingRepository mappingRepository,
    IUnitOfWork unitOfWork)
```

- `IStudentProfileRepository`：学生档案表仓储
- `IStudentUserMappingRepository`：学生-用户关联表仓储，提供 `AddRangeAsync`
- `IUnitOfWork`：事务控制，提供 `SaveChangesAsync`

## 数据流描述（步骤序列）

### 创建学生档案流程 (`CreateStudent`)

1. gRPC 层接收 `CreateStudentRequest`，校验姓名非空、年级非 Unspecified、至少一个身份账户 ID、所有 ID 为合法 GUID 格式。
2. 调用 `StudentProfileDomainService.CreateAsync(name, grade, userIds)`。
3. 领域服务构建 `StudentProfileModel`：分配新 `Guid`、设置 `CreatedAt = DateTimeOffset.UtcNow`、`UpdatedAt = DateTimeOffset.UtcNow`。
4. 调用 `_repository.AddAsync(model)` 写入学生档案。
5. 将 `userIds` 映射为 `List<StudentUserMappingModel>`，调用 `_mappingRepository.AddRangeAsync(mappings)` 写入关联。
6. 调用 `_unitOfWork.SaveChangesAsync()` 提交事务。
7. 返回完整的 `StudentProfileModel`。
8. gRPC 层将模型转换为 `StudentDto` 返回。

## 错误处理策略

- **参数校验**：在 gRPC 层前置判空与格式检查，无效参数直接抛出 `RpcException(StatusCode.InvalidArgument)`。
- **事务保护**：学生档案与用户关联的写入由 `IUnitOfWork.SaveChangesAsync` 一次性提交，避免部分写入。
- **并发控制**：`updated_at` 列标记 `[ConcurrencyCheck]`，为后续更新操作的乐观并发控制提供基础。

## 依赖的外部模块接口

| 接口 | 提供能力 | 所在模块 |
| --- | --- | --- |
| `IStudentProfileRepository` | 学生档案 Add/GetById/Update/Delete/List | `Ruoyu.Study.Student.Domain.Repositories` |
| `IStudentUserMappingRepository` | 用户关联 AddRange/Delete/GetByStudentId | `Ruoyu.Study.Student.Domain.Repositories` |
| `IUnitOfWork` | 事务提交 `SaveChangesAsync` | `Ruoyu.Study.Student.Domain` |

## 可测试性设计

- **依赖注入接口化**：`IStudentProfileRepository`、`IStudentUserMappingRepository`、`IUnitOfWork` 全部通过构造函数注入，可被 Moq 替换。
- **时间可替换**：当前代码直接使用 `DateTimeOffset.UtcNow`；测试不依赖精确时间戳，只做范围断言。
- **失败路径可触发**：Moq `ThrowsAsync` 可模拟仓储/事务失败，验证回滚逻辑。
