# OpenSubjectQuery — 设计说明 (DESIGN)

## 本功能在项目中的目录与文件结构

```
src/services/ruoyu.student/
├── src/
│   ├── Domain/
│   │   ├── Models/
│   │   │   └── StudentOpenSubjectModel.cs          # 开放科目领域模型
│   │   ├── Services/
│   │   │   └── StudentOpenSubjectDomainService.cs   # 领域服务 (GetActiveSubjectsAsync, GetAllSubjectsAsync)
│   │   └── Repositories/
│   │       └── IStudentOpenSubjectRepository.cs     # 仓储接口
│   ├── Database/
│   │   └── Repositories/
│   │       └── StudentOpenSubjectRepository.cs      # 仓储实现 (EF Core + PostgreSQL)
│   ├── Service/
│   │   └── StudentManagementGrpcServiceImpl.cs      # gRPC 入口 (GetStudentOpenSubjects)
│   └── Contract/Protos/
│       └── student.proto                            # gRPC 消息定义
├── test/
│   └── Services/
│       └── StudentOpenSubjectDomainServiceTests.cs   # 单元测试
└── docs/modules/StudentOpenSubject/OpenSubjectQuery/         # 本文档所在目录
    ├── 01-FEATURE.md
    ├── 02-SPEC.md
    ├── 03-DESIGN.md
    ├── 04-TASKS.md
    ├── 05-TESTS.md
    └── 06-CONVENTIONS.md
```

本功能依赖 `student_open_subjects` 表，完整字段定义、索引和约束见 [database/tables/student_open_subjects.md](../../../database/tables/student_open_subjects.md)。

关键依赖项：

- 表：`student_open_subjects`
- 核心字段：`student_id`、`subject`、`open_start_date`、`open_end_date`
- 关键索引：`(student_id, subject)` 唯一约束、`(student_id, open_start_date, open_end_date)` 用于日期范围查询
- 外键：`student_id` → `student_profile(id)` ON DELETE CASCADE
- 事务边界：只读查询，无写入事务

## 关键接口签名和数据结构定义

### 领域模型

```csharp
// src/Domain/Models/StudentOpenSubjectModel.cs
public class StudentOpenSubjectModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StudentId { get; set; }
    public int Subject { get; set; }
    public DateOnly OpenStartDate { get; set; }
    public DateOnly? OpenEndDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// 检查在指定日期是否有效
    /// </summary>
    public bool IsActiveOn(DateOnly date)
    {
        return date >= OpenStartDate && (OpenEndDate == null || date <= OpenEndDate.Value);
    }
}
```

### 领域服务方法签名

```csharp
// src/Domain/Services/StudentOpenSubjectDomainService.cs

/// <summary>
/// 获取学生当前有效的开放学科
/// </summary>
public async Task<List<StudentOpenSubjectModel>> GetActiveSubjectsAsync(
    Guid studentId, DateOnly? currentDate = null);

/// <summary>
/// 获取学生所有开放学科（包括已过期的）
/// </summary>
public async Task<List<StudentOpenSubjectModel>> GetAllSubjectsAsync(Guid studentId);

/// <summary>
/// 检查学生对指定学科是否有当前有效的权限
/// 注意：此方法未暴露为 gRPC RPC，仅供领域内部调用。
/// </summary>
public async Task<bool> HasActiveSubjectAsync(Guid studentId, int subject);
```

### 仓储接口

```csharp
// src/Domain/Repositories/IStudentOpenSubjectRepository.cs

/// <summary>
/// 根据学生ID获取所有开放学科
/// </summary>
Task<List<StudentOpenSubjectModel>> GetByStudentIdAsync(Guid studentId);

/// <summary>
/// 根据学生ID获取当前有效的开放学科
/// </summary>
Task<List<StudentOpenSubjectModel>> GetActiveByStudentIdAsync(Guid studentId, DateOnly currentDate);
```

### gRPC 消息定义

```protobuf
// src/Contract/Protos/student.proto

message GetStudentOpenSubjectsRequest {
  string student_id = 1;
  bool active_only = 2;
}

message OpenSubjectDto {
  string id = 1;
  int32 subject = 2;
  string open_start_date = 3;
  string open_end_date = 4;
  bool is_active = 5;
}

message OpenSubjectsResponse {
  repeated OpenSubjectDto subjects = 1;
}
```

### 注入的外部依赖

```csharp
// 构造函数签名
public StudentOpenSubjectDomainService(
    IStudentOpenSubjectRepository repository)
```

- `IStudentOpenSubjectRepository`：开放科目仓储，提供 `GetByStudentIdAsync`、`GetActiveByStudentIdAsync`

## 数据流描述（步骤序列）

### 查询开放科目流程 (`GetStudentOpenSubjects`)

1. 客户端传入 `GetStudentOpenSubjectsRequest`（含 `student_id` 和 `active_only`）。
2. gRPC 服务层校验 `student_id` 格式，无效则抛出 `RpcException(StatusCode.InvalidArgument)`。
3. 根据 `active_only` 标志：
   - `true`：调用 `_openSubjectService.GetActiveSubjectsAsync(studentId)`，领域服务使用当前日期过滤。
   - `false`：调用 `_openSubjectService.GetAllSubjectsAsync(studentId)`，返回全部记录。
4. 领域服务调用仓储接口查询数据库，结果按 `subject` 升序排列。
5. gRPC 服务层将领域模型映射为 `OpenSubjectDto`：
   - `Id` → 字符串
   - `Subject` → int
   - `OpenStartDate` → `yyyy-MM-dd` 格式字符串
   - `OpenEndDate` → `yyyy-MM-dd` 格式字符串，NULL 时为空字符串
   - `IsActive` → 调用 `IsActiveOn(currentDate)` 计算
6. 返回 `OpenSubjectsResponse`。

## 错误处理策略

- **参数校验**：gRPC 服务层前置校验 `student_id` 格式，无效时返回 `INVALID_ARGUMENT`。
- **空结果**：学生无开放科目时返回空列表，不报错。
- **日志**：查询操作无需特殊日志记录；异常由上层中间件统一处理。

## 依赖的外部模块接口

| 接口 | 提供能力 | 所在模块 |
| --- | --- | --- |
| `IStudentOpenSubjectRepository` | 按 studentId 查询全部/有效开放科目 | `Ruoyu.Study.Student.Domain.Repositories` |

## 可测试性设计

- **依赖注入接口化**：`IStudentOpenSubjectRepository` 通过构造函数注入，可被 Moq 替换。
- **日期可替换**：`GetActiveSubjectsAsync` 接受可选 `currentDate` 参数，测试时可传入固定日期。
- **纯函数计算**：`IsActiveOn` 为模型上的纯函数，易于独立验证。
