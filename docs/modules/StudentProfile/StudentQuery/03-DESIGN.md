# StudentQuery — 设计说明 (DESIGN)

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
│   │   │   └── StudentProfileDomainService.cs  # 领域服务 (GetByIdAsync, ListAsync)
│   │   └── Repositories/
│   │       ├── IStudentProfileRepository.cs    # 学生档案仓储接口
│   │       └── IStudentUserMappingRepository.cs # 学生-用户关联仓储接口
│   ├── Database/
│   │   └── Repositories/
│   │       ├── StudentProfileRepository.cs     # 学生档案仓储实现 (含分页查询)
│   │       └── StudentUserMappingRepository.cs # 学生-用户关联仓储实现
│   ├── Service/
│   │   └── StudentManagementGrpcServiceImpl.cs # gRPC 实现 (GetStudent, ListStudents)
│   └── Contract/Protos/
│       └── student.proto                       # gRPC 契约定义
├── test/
│   └── Services/
│       └── StudentProfileDomainServiceTests.cs # 单元测试
└── docs/modules/StudentProfile/StudentQuery/           # 本文档所在目录
    ├── 01-FEATURE.md
    ├── 02-SPEC.md
    ├── 03-DESIGN.md
    ├── 04-TASKS.md
    ├── 05-TESTS.md
    └── 06-CONVENTIONS.md
```

## 关键接口签名和数据结构定义

### 领域服务方法签名

```csharp
// src/Domain/Services/StudentProfileDomainService.cs
public async Task<StudentProfileModel?> GetByIdAsync(Guid id)

public async Task<(List<StudentProfileModel> Items, int TotalCount)> ListAsync(
    string? nameFilter, Grade? gradeFilter, int page, int pageSize)
```

### gRPC 接口

```protobuf
// src/Contract/Protos/student.proto
rpc GetStudent(GetStudentRequest) returns (StudentDto);
rpc ListStudents(ListStudentsRequest) returns (PagedStudentResponse);

message GetStudentRequest {
  string student_id = 1;
}

message ListStudentsRequest {
  string name = 1;
  Grade grade = 2;
  int32 page = 3;
  int32 page_size = 4;
}

message PagedStudentResponse {
  repeated StudentDto items = 1;
  int32 total_count = 2;
  int32 page = 3;
  int32 page_size = 4;
}
```

### 仓储接口（相关方法）

```csharp
// src/Domain/Repositories/IStudentProfileRepository.cs
public interface IStudentProfileRepository
{
    Task<StudentProfileModel?> GetByIdAsync(Guid id);
    Task<(List<StudentProfileModel> Items, int TotalCount)> ListAsync(
        string? nameFilter, Grade? gradeFilter, int page, int pageSize);
}

// src/Domain/Repositories/IStudentUserMappingRepository.cs
public interface IStudentUserMappingRepository
{
    Task<List<StudentUserMappingModel>> GetByStudentIdAsync(Guid studentId);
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

- `IStudentProfileRepository`：学生档案表仓储，提供 `GetByIdAsync`、`ListAsync`
- `IStudentUserMappingRepository`：学生-用户关联表仓储，提供 `GetByStudentIdAsync`（用于填充 UserIds）
- `IUnitOfWork`：事务控制（查询操作不显式使用，但通过构造函数注入保持一致性）

## 数据流描述（步骤序列）

### 单条查询流程 (`GetStudent`)

1. gRPC 层接收 `GetStudentRequest`，校验学生 ID 为合法 GUID 格式。
2. 调用 `StudentProfileDomainService.GetByIdAsync(studentId)`。
3. 领域服务调用 `_repository.GetByIdAsync(id)` 查询学生档案；不存在则返回 `null`。
4. 调用 `_mappingRepository.GetByStudentIdAsync(id)` 查询关联的用户映射。
5. 将 `UserIds` 填充到模型中：`profile.UserIds = mappings.Select(m => m.UserId).ToList()`。
6. 返回 `StudentProfileModel`。
7. gRPC 层将模型转换为 `StudentDto` 返回；若为 `null` 则抛出 `RpcException(StatusCode.NotFound)`。

### 列表查询流程 (`ListStudents`)

1. gRPC 层接收 `ListStudentsRequest`，修正分页参数：`page = Math.Max(page, 1)`，`pageSize = Math.Clamp(pageSize > 0 ? pageSize : 20, 1, 100)`。
2. 将 `Grade.Unspecified` 转换为 `null`（不过滤年级），非空姓名作为模糊搜索条件。
3. 调用 `StudentProfileDomainService.ListAsync(nameFilter, gradeFilter, page, pageSize)`。
4. 领域服务调用 `_repository.ListAsync(nameFilter, gradeFilter, page, pageSize)` 获取分页结果。
5. 对每条记录调用 `_mappingRepository.GetByStudentIdAsync(item.Id)` 填充 `UserIds`。
6. 返回 `(Items, TotalCount)`。
7. gRPC 层构建 `PagedStudentResponse` 返回。

### 仓储层分页查询实现

```csharp
// StudentProfileRepository.ListAsync
var query = _dbContext.StudentProfiles.AsQueryable();
if (!string.IsNullOrWhiteSpace(nameFilter))
    query = query.Where(s => s.Name.Contains(nameFilter));
if (gradeFilter.HasValue)
    query = query.Where(s => s.Grade == (int)gradeFilter.Value);

var totalCount = await query.CountAsync();
var entities = await query
    .OrderByDescending(s => s.CreatedAt)
    .Skip((page - 1) * pageSize)
    .Take(pageSize)
    .ToListAsync();
```

## 错误处理策略

- **参数校验**：在 gRPC 层前置 GUID 格式检查，无效参数直接抛出 `RpcException(StatusCode.InvalidArgument)`。
- **不存在处理**：单条查询学生不存在时，gRPC 层抛出 `RpcException(StatusCode.NotFound)`。
- **分页参数修正**：gRPC 层对 `page` 和 `pageSize` 做边界修正，避免无效查询。

## 依赖的外部模块接口

| 接口 | 提供能力 | 所在模块 |
| --- | --- | --- |
| `IStudentProfileRepository` | 学生档案 GetById/List | `Ruoyu.Study.Student.Domain.Repositories` |
| `IStudentUserMappingRepository` | 用户关联 GetByStudentId | `Ruoyu.Study.Student.Domain.Repositories` |

## 可测试性设计

- **依赖注入接口化**：`IStudentProfileRepository`、`IStudentUserMappingRepository` 全部通过构造函数注入，可被 Moq 替换。
- **分页逻辑可验证**：通过 mock 仓储返回预设数据，验证分页参数修正和结果排序。
- **空结果可模拟**：mock `GetByIdAsync` 返回 `null`，验证 NotFound 处理。
