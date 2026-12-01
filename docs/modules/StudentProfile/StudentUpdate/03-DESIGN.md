# StudentUpdate — 设计说明 (DESIGN)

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
│   │   │   └── StudentProfileDomainService.cs  # 领域服务 (UpdateAsync, DeleteAsync)
│   │   └── Repositories/
│   │       ├── IStudentProfileRepository.cs    # 学生档案仓储接口
│   │       └── IStudentUserMappingRepository.cs # 学生-用户关联仓储接口
│   ├── Database/
│   │   ├── Entities/
│   │   │   └── StudentProfileEntity.cs         # EF Core 实体 (ConcurrencyCheck)
│   │   └── Repositories/
│   │       ├── StudentProfileRepository.cs     # 学生档案仓储实现
│   │       └── StudentUserMappingRepository.cs # 学生-用户关联仓储实现
│   ├── Service/
│   │   └── StudentManagementGrpcServiceImpl.cs # gRPC 实现 (UpdateStudent, DeleteStudent)
│   └── Contract/Protos/
│       └── student.proto                       # gRPC 契约定义
├── test/
│   └── Services/
│       └── StudentProfileDomainServiceTests.cs # 单元测试
└── docs/modules/StudentProfile/StudentUpdate/          # 本文档所在目录
    ├── 01-FEATURE.md
    ├── 02-SPEC.md
    ├── 03-DESIGN.md
    ├── 04-TASKS.md
    ├── 05-TESTS.md
    └── 06-CONVENTIONS.md
```

PostgreSQL 表 `student_profile` 列：`id (uuid, PK)`, `name (varchar(100), NOT NULL)`, `grade (int)`, `created_at (timestamptz)`, `updated_at (timestamptz, ConcurrencyCheck)`。

## 关键接口签名和数据结构定义

### 领域服务方法签名

```csharp
// src/Domain/Services/StudentProfileDomainService.cs
public async Task<bool> UpdateAsync(Guid id, string name, Grade grade, List<string>? userIds = null)

public async Task<bool> DeleteAsync(Guid id)
```

### gRPC 接口

```protobuf
// src/Contract/Protos/student.proto
rpc UpdateStudent(UpdateStudentRequest) returns (BoolResponse);
rpc DeleteStudent(DeleteStudentRequest) returns (BoolResponse);

message UpdateStudentRequest {
  string student_id = 1;
  string name = 2;
  Grade grade = 3;
  repeated string identity_account_ids = 4;
}

message DeleteStudentRequest {
  string student_id = 1;
}

message BoolResponse {
  bool success = 1;
  string error_message = 2;
}
```

### 仓储接口（相关方法）

```csharp
// src/Domain/Repositories/IStudentProfileRepository.cs
public interface IStudentProfileRepository
{
    Task<StudentProfileModel?> GetByIdAsync(Guid id);
    Task<bool> UpdateAsync(StudentProfileModel model);
    Task DeleteAsync(Guid id);
    // ... 其他方法
}

// src/Domain/Repositories/IStudentUserMappingRepository.cs
public interface IStudentUserMappingRepository
{
    Task DeleteByStudentIdAsync(Guid studentId);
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
- `IStudentUserMappingRepository`：学生-用户关联表仓储，提供 `DeleteByStudentIdAsync`、`AddRangeAsync`
- `IUnitOfWork`：事务控制，提供 `SaveChangesAsync`

## 数据流描述（步骤序列）

### 更新学生档案流程 (`UpdateStudent`)

1. gRPC 层接收 `UpdateStudentRequest`，校验学生 ID 为合法 GUID、姓名非空、Grade 不为 Unspecified（`Grade == 0` 时抛出 `StatusCode.InvalidArgument`）、身份账户 ID（若提供且数量 > 0）为合法 GUID 格式。
2. 调用 `StudentProfileDomainService.UpdateAsync(id, name, grade, userIds)`。
3. 领域服务调用 `_repository.GetByIdAsync(id)` 查询现有记录；不存在则返回 `false`。
4. 更新模型字段：`Name = name`、`Grade = grade`、`UpdatedAt = DateTimeOffset.UtcNow`。
5. 调用 `_repository.UpdateAsync(exist)` 写入更新。
6. 若 `userIds != null`：
   - 调用 `_mappingRepository.DeleteByStudentIdAsync(id)` 删除旧关联。
   - 构建新的 `StudentUserMappingModel` 列表，调用 `_mappingRepository.AddRangeAsync(mappings)` 写入新关联。
   - 更新 `exist.UserIds = userIds`。
7. 调用 `_unitOfWork.SaveChangesAsync()` 提交事务。
8. 返回 `true`。
9. gRPC 层返回 `BoolResponse { Success = result }`。

### 乐观并发控制

- `StudentProfileEntity.UpdatedAt` 标记 `[ConcurrencyCheck]`。
- EF Core 在 `SaveChanges` 时自动检查 `updated_at` 的 `OriginalValue` 是否与数据库一致。
- 若不一致，抛出 `DbUpdateConcurrencyException`，由上层中间件处理。

### 删除学生档案流程 (`DeleteStudent`)

1. gRPC 层接收 `DeleteStudentRequest`，校验学生 ID 为合法 GUID 格式。
2. 调用 `StudentProfileDomainService.DeleteAsync(studentId)`。
3. 领域服务调用 `_repository.GetByIdAsync(id)` 查询现有记录；不存在则返回 `false`。
4. 调用 `_mappingRepository.DeleteByStudentIdAsync(id)` 删除该学生的所有用户关联映射。
5. 调用 `_repository.DeleteAsync(id)` 删除学生档案。
6. 调用 `_unitOfWork.SaveChangesAsync()` 提交事务。
7. 返回 `true`。
8. gRPC 层返回 `BoolResponse { Success = result }`。

## 错误处理策略

- **参数校验**：在 gRPC 层前置判空与格式检查，无效参数直接抛出 `RpcException(StatusCode.InvalidArgument)`。
- **存在性检查**：领域服务层通过 `GetByIdAsync` 检查学生是否存在，不存在返回 `false`（更新和删除均适用）。
- **事务保护**：档案更新/删除与关联操作由 `IUnitOfWork.SaveChangesAsync` 一次性提交，避免部分写入。
- **并发冲突**：`DbUpdateConcurrencyException` 由上层 gRPC 拦截器捕获并转换为适当的错误响应。

## 依赖的外部模块接口

| 接口 | 提供能力 | 所在模块 |
| --- | --- | --- |
| `IStudentProfileRepository` | 学生档案 GetById/Update/Delete | `Ruoyu.Study.Student.Domain.Repositories` |
| `IStudentUserMappingRepository` | 用户关联 DeleteByStudentId/AddRange | `Ruoyu.Study.Student.Domain.Repositories` |
| `IUnitOfWork` | 事务提交 `SaveChangesAsync` | `Ruoyu.Study.Student.Domain` |

## 可测试性设计

- **依赖注入接口化**：`IStudentProfileRepository`、`IStudentUserMappingRepository`、`IUnitOfWork` 全部通过构造函数注入，可被 Moq 替换。
- **并发冲突可模拟**：通过 mock `_unitOfWork.SaveChangesAsync` 抛出 `DbUpdateConcurrencyException` 验证并发冲突处理。
- **失败路径可触发**：Moq `ThrowsAsync` 可模拟仓储/事务失败，验证回滚逻辑。
