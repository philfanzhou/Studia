# OpenSubjectSet — 设计说明 (DESIGN)

## 本功能在项目中的目录与文件结构

```
src/services/ruoyu.student/
├── src/
│   ├── Domain/
│   │   ├── Models/
│   │   │   └── StudentOpenSubjectModel.cs          # 开放科目领域模型
│   │   ├── Services/
│   │   │   └── StudentOpenSubjectDomainService.cs   # 领域服务 (SetStudentSubjectsAsync, ClearStudentSubjectsAsync)
│   │   └── Repositories/
│   │       └── IStudentOpenSubjectRepository.cs     # 仓储接口 (UpsertBatchAsync, DeleteByStudentIdAsync)
│   ├── Database/
│   │   ├── Entities/
│   │   │   └── StudentOpenSubjectEntity.cs          # 数据库实体
│   │   └── Repositories/
│   │       └── StudentOpenSubjectRepository.cs      # 仓储实现 (UpsertBatchAsync: 先删后插)
│   ├── Service/
│   │   └── StudentManagementGrpcServiceImpl.cs      # gRPC 入口 (SetStudentOpenSubjects)
│   └── Contract/Protos/
│       └── student.proto                            # gRPC 消息定义
├── test/
│   └── Services/
│       └── StudentOpenSubjectDomainServiceTests.cs   # 单元测试
└── docs/modules/StudentOpenSubject/OpenSubjectSet/           # 本文档所在目录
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
- 事务边界：学科设置与更新在同一 `SaveChangesAsync` 中提交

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
}
```

### 领域服务方法签名

```csharp
// src/Domain/Services/StudentOpenSubjectDomainService.cs

/// <summary>
/// 设置学生的开放学科
/// </summary>
public async Task SetStudentSubjectsAsync(
    Guid studentId, List<(int subject, DateOnly startDate, DateOnly? endDate)> subjects);

/// <summary>
/// 清空学生的所有开放学科
/// </summary>
public async Task ClearStudentSubjectsAsync(Guid studentId);
```

### 仓储接口

```csharp
// src/Domain/Repositories/IStudentOpenSubjectRepository.cs

/// <summary>
/// 批量插入或更新学科
/// </summary>
Task UpsertBatchAsync(Guid studentId, List<StudentOpenSubjectModel> subjects);

/// <summary>
/// 删除学生所有开放学科
/// </summary>
Task DeleteByStudentIdAsync(Guid studentId);
```

### gRPC 消息定义

```protobuf
// src/Contract/Protos/student.proto

message OpenSubjectItem {
  int32 subject = 1;
  string open_start_date = 2;
  string open_end_date = 3;
}

message SetOpenSubjectsRequest {
  string student_id = 1;
  repeated OpenSubjectItem subjects = 2;
}
```

### 注入的外部依赖

```csharp
// 构造函数签名
public StudentOpenSubjectDomainService(
    IStudentOpenSubjectRepository repository)
```

- `IStudentOpenSubjectRepository`：开放科目仓储，提供 `UpsertBatchAsync`、`DeleteByStudentIdAsync`

gRPC 服务层额外依赖 `IUnitOfWork.SaveChangesAsync` 提交事务。

## 数据流描述（步骤序列）

### 设置开放科目流程 (`SetStudentOpenSubjects`)

1. 客户端传入 `SetOpenSubjectsRequest`（含 `student_id` 和 `subjects` 列表）。
2. gRPC 服务层校验 `student_id` 格式，无效则抛出 `RpcException(StatusCode.InvalidArgument)`。
3. 若 `subjects` 列表为空：
   - 调用 `_openSubjectService.ClearStudentSubjectsAsync(studentId)`。
   - 调用 `_unitOfWork.SaveChangesAsync()` 提交事务。
   - 返回 `BoolResponse { Success = true }`。
4. 若 `subjects` 列表非空，逐条校验：
   - `subject` 范围 1–9，越界抛出 `INVALID_ARGUMENT`。
   - `open_start_date` 日期格式，非法抛出 `INVALID_ARGUMENT`。
   - `open_end_date` 日期格式（非空时），非法抛出 `INVALID_ARGUMENT`。
   - `open_end_date < open_start_date` 时抛出 `INVALID_ARGUMENT`。
5. 调用 `_openSubjectService.SetStudentSubjectsAsync(studentId, parsedSubjects)`。
6. 领域服务将入参转换为 `StudentOpenSubjectModel` 列表（自动生成 `Id`、`CreatedAt`、`UpdatedAt`）。
7. 仓储实现 `UpsertBatchAsync`：
   - 查询该学生现有记录并全部删除。
   - 批量插入新记录。
8. gRPC 服务层调用 `_unitOfWork.SaveChangesAsync()` 提交事务。
9. 返回 `BoolResponse { Success = true }`。

## 错误处理策略

- **参数校验**：gRPC 服务层前置校验 `student_id` 格式、科目范围、日期格式、日期逻辑。
- **事务保护**：先删后插在同一 `SaveChangesAsync` 中提交，保证原子性。
- **唯一约束**：数据库层 `(student_id, subject)` 唯一索引作为最终保障。
- **日志**：关键失败路径使用 `ILogger` 记录异常与上下文。

## 依赖的外部模块接口

| 接口 | 提供能力 | 所在模块 |
| --- | --- | --- |
| `IStudentOpenSubjectRepository` | 批量 UPSERT、按 studentId 删除 | `Ruoyu.Study.Student.Domain.Repositories` |
| `IUnitOfWork` | 事务提交 `SaveChangesAsync` | `Ruoyu.Study.Student.Domain` |

## 可测试性设计

- **依赖注入接口化**：`IStudentOpenSubjectRepository`、`IUnitOfWork` 通过构造函数注入，可被 Moq 替换。
- **参数校验可测试**：gRPC 层参数校验逻辑可通过集成测试验证。
- **仓储行为可验证**：Moq 可验证 `UpsertBatchAsync` 和 `DeleteByStudentIdAsync` 是否被正确调用。
