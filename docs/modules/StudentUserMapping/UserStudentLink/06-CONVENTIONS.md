# UserStudentLink — 约定与规范 (CONVENTIONS)

## 命名约定

- **命名空间**：领域代码使用 `Ruoyu.Study.Student.Domain.*`；数据库层使用 `Ruoyu.Study.Student.Database.*`。
- **类名**：领域服务采用 `XxxDomainService`；模型采用 `XxxModel`；仓储接口采用 `IXxxRepository`；仓储实现采用 `XxxRepository`；实体采用 `XxxEntity`。
- **方法名**：动词开头，遵循 `[动词][名词][Async]`，如 `LinkUserAsync`、`UnlinkUserAsync`、`GetUserIdsByStudentIdAsync`、`SetDefaultStudentAsync`。
- **返回值**：简单操作使用 `Task<bool>` 表示成功/失败；列表查询使用 `Task<List<T>>`。
- **私有方法**：采用 PascalCase；私有依赖注入字段采用 `_camelCase` 下划线前缀（如 `_mappingRepository`、`_profileRepository`、`_unitOfWork`）。
- **数据库**：表名 `student_user_mapping` 小写蛇形；列名 `student_id`、`user_id`、`is_default`；复合主键 `(student_id, user_id)`。
- **gRPC 方法**：使用业务语义命名，如 `LinkIdentityAccountToStudent`、`UnlinkIdentityAccountFromStudent`、`GetStudentsByIdentityAccountId`、`GetIdentityAccountsByStudentId`。

## 日志和安全要求

- **禁止记录敏感信息**：不得在日志中记录用户密码、Token 等敏感信息；`studentId` 和 `userId` 仅在错误上下文中记录，且不得与姓名/手机号等身份信息同时出现。
- **日志级别**：
  - `Information`：关键业务操作，如关联建立、关联解除。
  - `Warning`：业务规则拒绝，如解除最后一个关联被拒绝。
  - `Error`：事务失败、数据库异常。必须包含 `StudentId` 与 `UserId` 结构化属性以便排查。
- **权限控制**：关联操作仅管理员可执行；学生只能查询自己的关联用户；用户只能查询自己关联的学生。
- **错误消息**：对外返回的消息不应包含内部异常堆栈或数据库细节，应提供面向用户的简短描述（如"Student not found or account already linked"、"Student/mapping not found, or student must have at least one linked account"）。

## 错误消息格式约定

| 场景 | 消息文本 |
| --- | --- |
| 关联时学生不存在 | `"Student not found or account already linked"` |
| 解除时关联不存在或为最后关联 | `"Student/mapping not found, or student must have at least one linked account"` |
| gRPC 参数格式错误 | `"Invalid student_id format"` / `"Invalid identity_account_id format"` / `"Invalid account_id format"` |

> 注：领域服务内部通过返回 `bool` 表示操作结果，不抛出业务异常；gRPC 层根据返回值构造用户可见响应。

## 测试工具要求

- **框架**：`xUnit` 2.x。
- **Mock**：`Moq` 4.x；外部接口（仓储、工作单元）必须通过 Mock 替换，不得在测试中访问真实数据库。
- **断言风格**：使用 xUnit 内置 `Assert.Equal/NotEqual/True/False/NotNull/Null`；避免使用第三方 fluent 断言库以保持项目一致性。
- **异步**：测试方法必须为 `async Task`，使用 `await` 调用被测代码；禁止 `Task.Wait()` / `.Result`。
- **测试命名**：`[被测方法]_[场景]_[预期行为]`，如 `LinkUserAsync_WhenStudentNotFound_ShouldReturnFalse`。
- **数据准备**：在测试类构造函数中创建 Mock 对象和被测服务实例。
- **确定性**：GUID 使用 `Guid.NewGuid()` 生成，仅断言行为而非具体值。

## 代码风格

- 遵循项目现有 C# 风格：`PascalCase` 命名空间、类名、方法名、公共字段；`_camelCase` 私有字段。
- 使用文件顶部的 `using` 指令；不要使用 `this.` 前缀访问成员。
- 构造函数注入依赖的顺序应保持与 DI 容器注册顺序一致。
- 异步方法必须返回 `Task` / `Task<T>`，以 `Async` 后缀结尾。
- 所有数据访问必须通过仓储接口，禁止在领域服务中暴露 `DbContext` 或直接执行 SQL。
- 使用 `ConfigureAwait(false)` 避免同步上下文死锁。
- 数据库实体使用 `[Table]`、`[Column]`、`[Key]`、`[ForeignKey]` 等特性显式映射。

## 代码评审检查清单

- [ ] 方法命名动词准确、语义清晰、无缩写。
- [ ] 外部依赖均通过接口注入，可在测试中替换。
- [ ] 解除关联时至少保留一个用户关联的前置检查已存在。
- [ ] 数据库写入通过 `IUnitOfWork.SaveChangesAsync` 一次性提交，无部分写入。
- [ ] 日志未泄漏敏感信息；日志模板使用结构化参数。
- [ ] 测试命名遵循 `[方法]_[场景]_[预期]` 格式，场景覆盖成功、失败、边界。
- [ ] 无编译警告；`dotnet build --configuration Release` 通过。
