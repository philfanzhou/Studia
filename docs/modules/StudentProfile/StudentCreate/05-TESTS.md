# StudentCreate — 测试计划 (TESTS)

测试工具：`xUnit + Moq`。现有测试文件：`test/Services/StudentProfileDomainServiceTests.cs`。

## 单元测试 — Given-When-Then 格式

### UT-01 创建学生档案成功（验证 SPEC FR-01/FR-02/FR-07）

- **Given**：有效的姓名 "张三"、年级 `Grade.Middle1`、用户 ID 列表 `["user-1", "user-2"]`。
- **When**：调用 `StudentProfileDomainService.CreateAsync("张三", Grade.Middle1, userIds)`。
- **Then**：返回的 `StudentProfileModel.Id != Guid.Empty`；`Name == "张三"`；`Grade == Grade.Middle1`；`UserIds.Count == 2`；`CreatedAt` 接近当前时间（±5s）；`UpdatedAt` 接近当前时间（±5s）。

### UT-02 创建时写入用户关联映射（验证 SPEC FR-02）

- **Given**：有效的姓名、年级、用户 ID 列表 `["user-1"]`。
- **When**：调用 `CreateAsync`。
- **Then**：`_mappingRepository.AddRangeAsync` 被调用一次，传入的映射列表 `Count == 1`，且 `StudentId` 与返回的 `Id` 一致。

### UT-03 gRPC 层参数校验 — 空姓名（验证 SPEC FR-03）

- **Given**：`CreateStudentRequest { Name = "", Grade = Grade.Middle1, IdentityAccountIds = ["user-1"] }`。
- **When**：调用 `CreateStudent`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-04 gRPC 层参数校验 — 无效年级（验证 SPEC FR-04）

- **Given**：`CreateStudentRequest { Name = "张三", Grade = Grade.Unspecified, IdentityAccountIds = ["user-1"] }`。
- **When**：调用 `CreateStudent`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-05 gRPC 层参数校验 — 空用户列表（验证 SPEC FR-05）

- **Given**：`CreateStudentRequest { Name = "张三", Grade = Grade.Middle1, IdentityAccountIds = [] }`。
- **When**：调用 `CreateStudent`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-06 gRPC 层参数校验 — 非法 GUID（验证 SPEC FR-06）

- **Given**：`CreateStudentRequest { Name = "张三", Grade = Grade.Middle1, IdentityAccountIds = ["not-a-guid"] }`。
- **When**：调用 `CreateStudent`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`，错误消息包含 "not-a-guid"。

### UT-07 事务一致性 — 保存失败回滚（验证 SPEC FR-08）

- **Given**：有效的创建参数；mock `_unitOfWork.SaveChangesAsync` 抛出 `DbUpdateException`。
- **When**：调用 `CreateAsync`。
- **Then**：抛出 `DbUpdateException`；`_repository.AddAsync` 和 `_mappingRepository.AddRangeAsync` 被调用但数据未持久化。

## 集成测试

### IT-01 端到端创建 → 查询

1. 使用真实的测试数据库上下文。
2. 调用 `CreateStudent` gRPC 方法创建学生。
3. 使用 `GetStudent` 查询刚创建的学生。
4. 断言返回的 `StudentDto` 字段与创建时输入一致。

## 边界和异常测试

- EX-01 姓名恰好 100 字符 → 创建成功。
- EX-02 姓名超过 100 字符 → 数据库 MaxLength(100) 约束拒绝（非 gRPC 层 InvalidArgument 错误）。
- EX-03 姓名仅含空格 → gRPC 层返回 InvalidArgument（`IsNullOrWhiteSpace` 校验）。
- EX-04 多个身份账户 ID 中部分非法 → gRPC 层返回 InvalidArgument 并列出所有非法 ID。

## 现有测试映射（到 SPEC 功能要求）

| 测试方法 | 验证 SPEC 项 |
| --- | --- |
| `CreateAsync_ShouldCreateStudentProfile` | FR-01, FR-07 |
| `CreateAsync_ShouldCreateUserMappings` | FR-02 |
| `CreateStudent_NameIsRequired` | FR-03 |
| `CreateStudent_GradeIsRequired` | FR-04 |
| `CreateStudent_AtLeastOneAccountId` | FR-05 |
| `CreateStudent_InvalidGuidFormat` | FR-06 |
| `CreateAsync_TransactionFailure_ShouldRollback` | FR-08 |
