# StudentQuery — 测试计划 (TESTS)

测试工具：`xUnit + Moq`。现有测试文件：`test/Services/StudentProfileDomainServiceTests.cs`。

## 单元测试 — Given-When-Then 格式

### UT-01 单条查询成功（验证 SPEC FR-01）

- **Given**：已存在的学生档案（ID = `existingId`），关联用户 `["user-1", "user-2"]`。
- **When**：调用 `GetByIdAsync(existingId)`。
- **Then**：返回的 `StudentProfileModel` 不为 `null`；`Id == existingId`；`UserIds.Count == 2`；`UserIds` 包含 "user-1" 和 "user-2"。

### UT-02 学生不存在（验证 SPEC FR-02）

- **Given**：不存在的学生 ID = `Guid.NewGuid()`。
- **When**：调用 `GetByIdAsync(id)`。
- **Then**：返回 `null`；gRPC 层抛出 `RpcException(StatusCode.NotFound, "Student not found")`。

### UT-03 列表查询 — 按年级筛选（验证 SPEC FR-03/FR-04）

- **Given**：数据库中有多条不同年级的学生记录。
- **When**：调用 `ListAsync(nameFilter: null, gradeFilter: Grade.Middle1, page: 1, pageSize: 10)`。
- **Then**：返回的 `Items` 仅包含年级为 `Middle1` 的学生；`Items` 按 `CreatedAt` 降序排列。

### UT-04 列表查询 — 按姓名模糊搜索（验证 SPEC FR-03）

- **Given**：数据库中有姓名为"张三"和"李四"的学生。
- **When**：调用 `ListAsync(nameFilter: "张", gradeFilter: null, page: 1, pageSize: 10)`。
- **Then**：返回的 `Items` 仅包含姓名含"张"的学生。

### UT-05 分页参数修正（验证 SPEC FR-05）

- **Given**：数据库中有足够多的学生记录。
- **When**：通过 gRPC 传入 `page = 0`、`pageSize = 200`。
- **Then**：gRPC 层修正为 `page = 1`、`pageSize = 100`；返回的 `PagedStudentResponse.Page == 1`、`PageSize == 100`。

### UT-06 分页元数据（验证 SPEC FR-06）

- **Given**：数据库中有 25 条符合条件的学生记录。
- **When**：调用 `ListAsync(null, null, 1, 10)`。
- **Then**：`TotalCount == 25`；`Items.Count == 10`。

### UT-07 gRPC 层参数校验 — 非法学生 ID（验证 SPEC FR-07）

- **Given**：`GetStudentRequest { StudentId = "not-a-guid" }`。
- **When**：调用 `GetStudent`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

## 集成测试

### IT-01 端到端创建 → 列表查询 → 单条查询

1. 使用真实的测试数据库上下文。
2. 创建 3 个不同年级的学生档案。
3. 调用 `ListStudents` 按年级筛选，断言返回正确数量。
4. 对其中一个学生调用 `GetStudent`，断言返回完整信息含 UserIds。

## 边界和异常测试

- EX-01 查询空结果（无匹配条件）→ `Items` 为空列表，`TotalCount == 0`。
- EX-02 `pageSize = 0` → gRPC 层修正为 20。
- EX-03 `page = -1` → gRPC 层修正为 1。
- EX-04 `Grade.Unspecified` → 不作为筛选条件，返回所有年级。

## 现有测试映射（到 SPEC 功能要求）

| 测试方法 | 验证 SPEC 项 |
| --- | --- |
| `GetByIdAsync_ShouldReturnStudentWithUserIds` | FR-01 |
| `GetByIdAsync_WhenStudentNotFound_ShouldReturnNull` | FR-02 |
| `ListAsync_ShouldFilterByGrade` | FR-03, FR-04 |
| `ListAsync_ShouldFilterByName` | FR-03 |
| `ListStudents_ShouldClampPageSize` | FR-05 |
| `ListAsync_ShouldReturnCorrectTotalCount` | FR-06 |
| `GetStudent_InvalidStudentId` | FR-07 |
