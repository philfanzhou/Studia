# StudentCreate — 约定与规范 (CONVENTIONS)

## 命名约定

- **命名空间**：领域代码使用 `Ruoyu.Study.Student.Domain.*`；数据库层使用 `Ruoyu.Study.Student.Database.*`。
- **类名**：领域服务采用 `XxxDomainService`；模型采用 `XxxModel`；仓储接口采用 `IXxxRepository`；仓储实现采用 `XxxRepository`；枚举使用 PascalCase（如 `Grade`）。
- **方法名**：动词开头，遵循 `[动词][名词][Async]`，如 `CreateAsync`、`GetByIdAsync`、`UpdateAsync`。
- **返回值类**：gRPC 层使用 proto 定义的响应类型（如 `StudentDto`、`BoolResponse`）；领域层直接返回模型或基础类型。
- **私有字段**：采用 `_camelCase` 下划线前缀（如 `_repository`、`_mappingRepository`、`_unitOfWork`）。
- **数据库**：表名 `student_profile` 小写蛇形；列名 `id`、`name`、`grade`、`created_at`、`updated_at`；关联表 `student_user_mapping`。

## 日志和安全要求

- **禁止记录敏感信息**：不得在日志中记录完整的身份账户 ID 列表；`StudentId` 仅在错误上下文中记录。
- **日志级别**：
  - `Information`：关键操作，例如学生档案创建成功。
  - `Warning`：非致命错误。
  - `Error`：事务失败、数据库写入失败。必须包含 `StudentId` 结构化属性以便排查。
- **错误消息**：对外返回的 gRPC 错误消息不应包含内部异常堆栈或数据库细节，应提供面向用户的简短描述（如 "Name is required"、"Invalid student_id format"）。

## 错误消息格式约定

| 场景 | 消息文本（英文） |
| --- | --- |
| 姓名为空 | `"Name is required"` |
| 年级未指定 | `"Grade is required"` |
| 无身份账户 ID | `"At least one Identity Account ID is required"` |
| 非法 GUID 格式 | `"Invalid Identity Account IDs: {ids}"` |
| 学生不存在 | `"Student not found"` |

> 注：领域服务内部 `throw` 原始异常时应保留异常类型与消息，由 gRPC 拦截器统一转换为用户可见响应。

## 测试工具要求

- **框架**：`xUnit` 2.x。
- **Mock**：`Moq` 4.x；外部依赖（仓储、工作单元）必须通过 Mock 替换，不得在测试中访问真实数据库。
- **断言风格**：使用 xUnit 内置 `Assert.Equal/NotEqual/True/False/NotNull/Null`；避免使用第三方 fluent 断言库以保持项目一致性。
- **异步**：测试方法必须为 `async Task`，使用 `await` 调用被测代码；禁止 `Task.Wait()` / `.Result`。
- **测试命名**：`[被测方法]_[场景]_[预期行为]`，如 `CreateAsync_ShouldCreateStudentProfile`。
- **确定性**：时间字段仅做范围断言（如 `±5s`）；GUID 只断言不等于 `Guid.Empty`。

## 代码风格

- 遵循项目现有 C# 风格：`PascalCase` 命名空间、类名、方法名、公共字段；`_camelCase` 私有字段。
- 使用文件顶部的 `using` 指令；不要使用 `this.` 前缀访问成员。
- 构造函数注入依赖的顺序应保持与 DI 容器注册顺序一致。
- 异步方法必须返回 `Task` / `Task<T>`，以 `Async` 后缀结尾。
- 公共方法在必要时应提供参数 guard（例如姓名判空、年级判 Unspecified、用户列表判空）。
- 禁止在领域服务中暴露 `DbContext` 或直接执行 SQL；所有数据访问必须通过仓储接口。
- 数据库并发字段 `updated_at` 在 Entity 上标记 `[ConcurrencyCheck]`，以保证乐观并发检测生效。
