# OpenSubjectQuery — 测试计划 (TESTS)

测试工具：`xUnit + Moq`。现有测试文件：`test/Services/StudentOpenSubjectDomainServiceTests.cs`。

## 单元测试 — Given-When-Then 格式

### UT-01 全量查询开放科目（验证 SPEC FR-01）

- **Given**：mock `IStudentOpenSubjectRepository.GetByStudentIdAsync` 返回 3 条记录（subject 分别为 1、3、5）。
- **When**：调用 `GetAllSubjectsAsync(studentId)`。
- **Then**：返回列表长度为 3，按 `subject` 升序排列。

### UT-02 active_only 过滤查询（验证 SPEC FR-02）

- **Given**：mock `IStudentOpenSubjectRepository.GetActiveByStudentIdAsync` 返回 2 条生效中的记录。
- **When**：调用 `GetActiveSubjectsAsync(studentId, currentDate)`。
- **Then**：返回列表长度为 2，所有记录的 `IsActiveOn(currentDate)` 为 `true`。

### UT-03 active_only 使用默认日期（验证 SPEC FR-02）

- **Given**：不传入 `currentDate` 参数。
- **When**：调用 `GetActiveSubjectsAsync(studentId)`。
- **Then**：领域服务使用 `DateTimeOffset.UtcNow` 计算当前日期，调用仓储的 `GetActiveByStudentIdAsync`。

### UT-04 空结果查询（验证 SPEC FR-05）

- **Given**：mock 仓储返回空列表。
- **When**：调用 `GetAllSubjectsAsync(studentId)`。
- **Then**：返回空列表，不抛异常。

### UT-05 gRPC 层参数校验（验证 SPEC FR-03）

- **Given**：传入无效格式的 `student_id`（如 `"not-a-guid"`）。
- **When**：调用 `GetStudentOpenSubjects(request, context)`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-06 gRPC 层 DTO 映射（验证 SPEC FR-04）

- **Given**：mock 领域服务返回含 1 条记录的列表，`OpenEndDate` 为 NULL。
- **When**：调用 `GetStudentOpenSubjects(request, context)`。
- **Then**：返回的 `OpenSubjectDto.OpenEndDate` 为空字符串，`OpenStartDate` 格式为 `yyyy-MM-dd`，`IsActive` 由 `IsActiveOn` 计算得出。

## 集成测试

### IT-01 查询 → 验证排序与过滤

1. 使用真实测试数据库上下文插入 3 条记录（含 1 条已过期）。
2. `GetAllSubjectsAsync` 返回 3 条且按 `subject` 排序。
3. `GetActiveSubjectsAsync` 返回 2 条（排除已过期的）。

## 边界和异常测试

- EX-01 `student_id` 为空字符串 → gRPC 返回 `INVALID_ARGUMENT`。
- EX-02 `OpenEndDate` 恰好等于当前日期 → `IsActiveOn` 返回 `true`。
- EX-03 `OpenStartDate` 恰好等于当前日期 → `IsActiveOn` 返回 `true`。
- EX-04 `OpenEndDate` 为 NULL → `IsActiveOn` 对任何 >= `OpenStartDate` 的日期返回 `true`。

## 现有测试映射（到 SPEC 功能要求）

| 测试方法 | 验证 SPEC 项 |
| --- | --- |
| `GetAllSubjectsAsync_ShouldReturnAllSubjects` | FR-01 |
| `GetActiveSubjectsAsync_ShouldReturnOnlyActive` | FR-02 |
| `GetStudentOpenSubjects_InvalidStudentId_ShouldThrowRpcException` | FR-03 |
| `GetStudentOpenSubjects_ShouldMapDtoCorrectly` | FR-04 |
| `GetAllSubjectsAsync_NoSubjects_ShouldReturnEmptyList` | FR-05 |
