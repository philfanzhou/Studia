# StudentUpdate — 约定与规范 (CONVENTIONS)

## 命名约定

- **命名空间**：领域代码使用 `Ruoyu.Study.Student.Domain.*`；数据库层使用 `Ruoyu.Study.Student.Database.*`。
- **类名**：领域服务采用 `XxxDomainService`；模型采用 `XxxModel`；仓储接口采用 `IXxxRepository`；仓储实现采用 `XxxRepository`。
- **方法名**：动词开头，遵循 `[动词][名词][Async]`，如 `UpdateAsync`、`DeleteByStudentIdAsync`。
- **返回值类**：gRPC 层使用 proto 定义的 `BoolResponse`（含 `Success` 布尔和 `ErrorMessage` 字符串）；领域层返回 `bool`。
- **私有字段**：采用 `_camelCase` 下划线前缀（如 `_repository`、`_mappingRepository`、`_unitOfWork`）。
- **数据库**：表名 `student_profile` 小写蛇形；并发字段 `updated_at` 标记 `[ConcurrencyCheck]`。

## 日志和安全要求

- **禁止记录敏感信息**：不得在日志中记录完整的身份账户 ID 列表；`StudentId` 仅在错误上下文中记录。
- **日志级别**：
  - `Information`：关键操作，例如学生档案更新成功。
  - `Warning`：非致命错误。
  - `Error`：事务失败、并发冲突。必须包含 `StudentId` 结构化属性以便排查。
- **错误消息**：对外返回的 gRPC 错误消息不应包含内部异常堆栈或数据库细节，应提供面向用户的简短描述（如 "Student not found"、"Invalid student_id format"）。

## 错误消息格式约定

| 场景 | 消息文本（英文） |
| --- | --- |
| 学生 ID 格式无效 | `"Invalid student_id format"` |
| 姓名为空 | `"Name is required"` |
| Grade 为 Unspecified | `"Grade is required"` |
| 身份账户 ID 格式无效 | `"Invalid Identity Account IDs: {ids}"` |
| 学生不存在 | `"Student not found"` |
| 并发冲突 | 由 EF Core 抛出 `DbUpdateConcurrencyException`，上层统一处理 |

> 注：UpdateStudent 与 CreateStudent 统一校验 Grade.Unspecified，Grade 为 0 时抛出 `StatusCode.InvalidArgument`；姓名长度 ≤ 100 由数据库 MaxLength(100) 约束保证，非 gRPC 层校验。

> 注：领域服务内部 `throw` 原始异常时应保留异常类型与消息，由 gRPC 拦截器统一转换为用户可见响应。

## 测试工具要求

- **框架**：`xUnit` 2.x。
- **Mock**：`Moq` 4.x；外部依赖（仓储、工作单元）必须通过 Mock 替换，不得在测试中访问真实数据库。
- **断言风格**：使用 xUnit 内置 `Assert.Equal/NotEqual/True/False/NotNull/Null`；避免使用第三方 fluent 断言库以保持项目一致性。
- **异步**：测试方法必须为 `async Task`，使用 `await` 调用被测代码；禁止 `Task.Wait()` / `.Result`。
- **测试命名**：`[被测方法]_[场景]_[预期行为]`，如 `UpdateAsync_WhenStudentNotFound_ShouldReturnFalse`。
- **确定性**：时间字段仅做范围断言（如 `±5s`）。

## 代码风格

- 遵循项目现有 C# 风格：`PascalCase` 命名空间、类名、方法名、公共字段；`_camelCase` 私有字段。
- 使用文件顶部的 `using` 指令；不要使用 `this.` 前缀访问成员。
- 构造函数注入依赖的顺序应保持与 DI 容器注册顺序一致。
- 异步方法必须返回 `Task` / `Task<T>`，以 `Async` 后缀结尾。
- 禁止在领域服务中暴露 `DbContext` 或直接执行 SQL；所有数据访问必须通过仓储接口。
- 数据库并发字段 `updated_at` 在 Entity 上标记 `[ConcurrencyCheck]`，以保证乐观并发检测生效。
- 用户关联替换采用"先删后增"策略，在同一事务中完成。
- 删除操作采用"先删映射再删档案"策略，在同一事务中完成，确保数据一致性。
