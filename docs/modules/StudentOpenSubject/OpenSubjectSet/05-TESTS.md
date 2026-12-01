# OpenSubjectSet — 测试计划 (TESTS)

测试工具：`xUnit + Moq`。现有测试文件：`test/Services/StudentOpenSubjectDomainServiceTests.cs`。

## 单元测试 — Given-When-Then 格式

### UT-01 批量设置开放科目（验证 SPEC FR-01/FR-02）

- **Given**：一个有效的 `studentId` 和 3 条科目配置（subject=1,3,5，含日期范围）。
- **When**：调用 `SetStudentSubjectsAsync(studentId, subjects)`。
- **Then**：仓储的 `UpsertBatchAsync` 被调用，传入的模型列表长度为 3，每条记录的 `StudentId`、`Subject`、`OpenStartDate`、`OpenEndDate` 与入参一致，`Id != Guid.Empty`。

### UT-02 清空学生科目（验证 SPEC FR-03）

- **Given**：一个有效的 `studentId`。
- **When**：调用 `ClearStudentSubjectsAsync(studentId)`。
- **Then**：仓储的 `DeleteByStudentIdAsync` 被调用且参数为该 `studentId`。

### UT-03 gRPC 层空列表清空（验证 SPEC FR-03）

- **Given**：`SetOpenSubjectsRequest` 中 `subjects` 列表为空。
- **When**：调用 `SetStudentOpenSubjects(request, context)`。
- **Then**：调用 `ClearStudentSubjectsAsync` 和 `SaveChangesAsync`，返回 `BoolResponse { Success = true }`。

### UT-04 gRPC 层科目越界校验（验证 SPEC FR-04）

- **Given**：`subjects` 中包含 `subject = 0` 或 `subject = 10`。
- **When**：调用 `SetStudentOpenSubjects(request, context)`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-05 gRPC 层日期格式校验（验证 SPEC FR-05）

- **Given**：`subjects` 中包含非法日期字符串（如 `"not-a-date"`）。
- **When**：调用 `SetStudentOpenSubjects(request, context)`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-06 gRPC 层日期逻辑校验（验证 SPEC FR-06）

- **Given**：`subjects` 中 `open_end_date < open_start_date`。
- **When**：调用 `SetStudentOpenSubjects(request, context)`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-07 gRPC 层 student_id 格式校验（验证 SPEC FR-07）

- **Given**：`student_id` 为非 GUID 格式。
- **When**：调用 `SetStudentOpenSubjects(request, context)`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-08 设置成功返回（验证 SPEC FR-08）

- **Given**：有效的 `student_id` 和科目列表。
- **When**：调用 `SetStudentOpenSubjects(request, context)`。
- **Then**：返回 `BoolResponse { Success = true, ErrorMessage = "" }`。

## 集成测试

### IT-01 设置 → 查询 → 验证

1. 使用真实测试数据库上下文。
2. 调用 `SetStudentSubjectsAsync` 设置 3 条科目。
3. 调用 `SaveChangesAsync`。
4. 调用 `GetAllSubjectsAsync` 查询，断言返回 3 条且内容与设置一致。

### IT-02 设置 → 清空 → 验证

1. 先设置 3 条科目。
2. 调用 `ClearStudentSubjectsAsync`。
3. 调用 `SaveChangesAsync`。
4. 查询返回空列表。

### IT-03 设置 → 重新设置 → 验证替换

1. 先设置 3 条科目（subject=1,2,3）。
2. 重新设置 2 条科目（subject=4,5）。
3. 查询仅返回 subject=4,5，旧记录无残留。

## 边界和异常测试

- EX-01 `student_id` 为空字符串 → gRPC 返回 `INVALID_ARGUMENT`。
- EX-02 `open_end_date` 为空字符串 → 视为 NULL（永久有效），不报错。
- EX-03 同一请求中包含重复 `subject` → 由数据库唯一约束报错。
- EX-04 `open_end_date` 恰好等于 `open_start_date` → 合法，不报错。

## 现有测试映射（到 SPEC 功能要求）

| 测试方法 | 验证 SPEC 项 |
| --- | --- |
| `SetStudentSubjectsAsync_ShouldCallUpsertBatch` | FR-01, FR-02 |
| `ClearStudentSubjectsAsync_ShouldCallDeleteByStudentId` | FR-03 |
| `SetStudentOpenSubjects_InvalidStudentId_ShouldThrowRpcException` | FR-07 |
| `SetStudentOpenSubjects_InvalidSubject_ShouldThrowRpcException` | FR-04 |
| `SetStudentOpenSubjects_InvalidDate_ShouldThrowRpcException` | FR-05 |
| `SetStudentOpenSubjects_EndDateBeforeStartDate_ShouldThrowRpcException` | FR-06 |
| `SetStudentOpenSubjects_EmptyList_ShouldClear` | FR-03 |
| `SetStudentOpenSubjects_Success_ShouldReturnTrue` | FR-08 |
