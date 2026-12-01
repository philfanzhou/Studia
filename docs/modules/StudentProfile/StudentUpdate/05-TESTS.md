# StudentUpdate — 测试计划 (TESTS)

测试工具：`xUnit + Moq`。现有测试文件：`test/Services/StudentProfileDomainServiceTests.cs`。

## 单元测试 — Given-When-Then 格式

### UT-01 更新学生档案成功（验证 SPEC FR-01）

- **Given**：已存在的学生档案（ID = `existingId`，Name = "旧名"，Grade = `Grade.Primary1`）。
- **When**：调用 `UpdateAsync(existingId, "新名", Grade.Middle1)`。
- **Then**：返回 `true`；`Name == "新名"`；`Grade == Grade.Middle1`；`UpdatedAt` 接近当前时间（±5s）。

### UT-02 学生不存在（验证 SPEC FR-02）

- **Given**：不存在的学生 ID = `Guid.NewGuid()`。
- **When**：调用 `UpdateAsync(id, "新名", Grade.Middle1)`。
- **Then**：返回 `false`；`_repository.UpdateAsync` 未被调用。

### UT-03 替换用户关联（验证 SPEC FR-03/FR-04）

- **Given**：已存在的学生档案（ID = `existingId`），提供新的 `userIds = ["new-user-1", "new-user-2"]`。
- **When**：调用 `UpdateAsync(existingId, "新名", Grade.Middle1, userIds)`。
- **Then**：`_mappingRepository.DeleteByStudentIdAsync(existingId)` 被调用；`_mappingRepository.AddRangeAsync` 被调用，传入 2 条映射。

### UT-04 不提供用户列表时不替换关联（验证 SPEC FR-03 负面场景）

- **Given**：已存在的学生档案，`userIds = null`。
- **When**：调用 `UpdateAsync(existingId, "新名", Grade.Middle1, null)`。
- **Then**：`_mappingRepository.DeleteByStudentIdAsync` 未被调用；`_mappingRepository.AddRangeAsync` 未被调用。

### UT-05 乐观并发冲突（验证 SPEC FR-05）

- **Given**：已存在的学生档案；mock `_unitOfWork.SaveChangesAsync` 抛出 `DbUpdateConcurrencyException`。
- **When**：调用 `UpdateAsync(existingId, "新名", Grade.Middle1)`。
- **Then**：抛出 `DbUpdateConcurrencyException`。

### UT-06 gRPC 层参数校验 — 非法学生 ID（验证 SPEC FR-06）

- **Given**：`UpdateStudentRequest { StudentId = "not-a-guid", Name = "新名", Grade = Grade.Middle1 }`。
- **When**：调用 `UpdateStudent`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-07 gRPC 层参数校验 — 空姓名（验证 SPEC FR-06）

- **Given**：`UpdateStudentRequest { StudentId = validGuid, Name = "", Grade = Grade.Middle1 }`。
- **When**：调用 `UpdateStudent`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-08 删除学生档案成功（验证 SPEC FR-07/FR-08）

- **Given**：已存在的学生档案（ID = `existingId`），关联用户映射。
- **When**：调用 `DeleteAsync(existingId)`。
- **Then**：返回 `true`；`_mappingRepository.DeleteByStudentIdAsync(existingId)` 被调用；`_repository.DeleteAsync(existingId)` 被调用。

### UT-09 删除不存在的学生（验证 SPEC FR-09）

- **Given**：不存在的学生 ID = `Guid.NewGuid()`。
- **When**：调用 `DeleteAsync(id)`。
- **Then**：返回 `false`；`_mappingRepository.DeleteByStudentIdAsync` 未被调用；`_repository.DeleteAsync` 未被调用。

### UT-10 删除事务一致性 — 保存失败回滚（验证 SPEC FR-08）

- **Given**：已存在的学生档案；mock `_unitOfWork.SaveChangesAsync` 抛出 `DbUpdateException`。
- **When**：调用 `DeleteAsync(existingId)`。
- **Then**：抛出 `DbUpdateException`；映射删除和档案删除均未持久化。

### UT-11 DeleteStudent gRPC 层参数校验 — 非法学生 ID（验证 SPEC FR-10）

- **Given**：`DeleteStudentRequest { StudentId = "not-a-guid" }`。
- **When**：调用 `DeleteStudent`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

## 集成测试

### IT-01 端到端更新 → 查询

1. 使用真实的测试数据库上下文。
2. 先创建一个学生档案。
3. 调用 `UpdateStudent` gRPC 方法更新姓名和年级。
4. 使用 `GetStudent` 查询更新后的学生。
5. 断言返回的 `StudentDto` 字段已更新。

### IT-02 端到端删除 → 查询确认

1. 使用真实的测试数据库上下文。
2. 先创建一个学生档案。
3. 调用 `DeleteStudent` gRPC 方法删除该学生。
4. 使用 `GetStudent` 查询该学生，断言返回 NotFound。

## 边界和异常测试

- EX-01 更新时事务失败（`SaveChangesAsync` 抛出 `DbUpdateException`）→ 异常被传播，数据不变。
- EX-02 提供空的用户 ID 列表（`identity_account_ids` 为空）→ 不替换关联。
- EX-03 姓名恰好 100 字符 → 更新成功。
- EX-04 并发更新同一条记录 → 后提交者抛出 `DbUpdateConcurrencyException`。
- EX-05 删除时事务失败（`SaveChangesAsync` 抛出 `DbUpdateException`）→ 异常被传播，数据不变。
- EX-06 删除不存在的学生 → 返回 `BoolResponse { Success = false }`。

## 现有测试映射（到 SPEC 功能要求）

| 测试方法 | 验证 SPEC 项 |
| --- | --- |
| `UpdateAsync_ShouldUpdateStudentProfile` | FR-01 |
| `UpdateAsync_WhenStudentNotFound_ShouldReturnFalse` | FR-02 |
| `UpdateAsync_WithUserIds_ShouldReplaceMappings` | FR-03, FR-04 |
| `UpdateAsync_WithoutUserIds_ShouldNotReplaceMappings` | FR-03 |
| `UpdateAsync_ConcurrencyConflict_ShouldThrow` | FR-05 |
| `UpdateStudent_InvalidStudentId` | FR-06 |
| `UpdateStudent_NameIsRequired` | FR-06 |
| `DeleteAsync_ShouldDeleteStudentAndMappings` | FR-07, FR-08 |
| `DeleteAsync_WhenStudentNotFound_ShouldReturnFalse` | FR-09 |
| `DeleteAsync_TransactionFailure_ShouldRollback` | FR-08 |
| `DeleteStudent_InvalidStudentId` | FR-10 |
