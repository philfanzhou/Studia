# OpenSubjectQuery — 约定与规范 (CONVENTIONS)

## 命名约定

- **命名空间**：领域代码使用 `Ruoyu.Study.Student.Domain.*`；数据库层使用 `Ruoyu.Study.Student.Database.*`。
- **类名**：领域服务采用 `XxxDomainService`；模型采用 `XxxModel`；仓储接口采用 `IXxxRepository`；仓储实现采用 `XxxRepository`。
- **方法名**：动词开头，遵循 `[动词][名词][Async]`，如 `GetActiveSubjectsAsync`、`GetAllSubjectsAsync`。
- **字段**：私有依赖注入字段采用 `_camelCase` 下划线前缀（如 `_repository`、`_openSubjectService`）。
- **数据库**：表名 `student_open_subjects` 小写蛇形；时间列 `created_at`、`updated_at`；日期列 `open_start_date`、`open_end_date`。

## 日志和安全要求

- **禁止记录敏感信息**：不得在日志中记录学生姓名、手机号等身份信息；`studentId` 仅在错误上下文中记录。
- **日志级别**：
  - `Information`：关键查询操作（可选）。
  - `Warning`：查询异常（如数据库连接失败）。
  - `Error`：未预期的异常。
- **错误消息**：对外返回的 gRPC 错误消息不应包含内部异常堆栈或数据库细节，应提供面向用户的简短描述（如 `"Invalid student_id format"`）。

## 错误消息格式约定

| 场景 | 消息文本（英文） |
| --- | --- |
| student_id 格式无效 | `"Invalid student_id format"` |

> 注：领域服务内部 `throw` 原始异常时应保留异常类型与消息，由上层 gRPC 中间件统一转换为用户可见响应。

## 测试工具要求

- **框架**：`xUnit` 2.x。
- **Mock**：`Moq` 4.x；仓储接口必须通过 Mock 替换，不得在测试中访问真实数据库。
- **断言风格**：使用 xUnit 内置 `Assert.Equal/NotEqual/True/False/NotNull/Null/Empty/Contains`。
- **异步**：测试方法必须为 `async Task`，使用 `await` 调用被测代码；禁止 `Task.Wait()` / `.Result`。
- **测试命名**：`[被测方法]_[场景]_[预期行为]`，如 `GetActiveSubjectsAsync_ShouldReturnOnlyActive`。
- **确定性**：日期字段使用固定 `DateOnly` 传入，不依赖系统时间。

## 代码风格

- 遵循项目现有 C# 风格：`PascalCase` 命名空间、类名、方法名、公共字段；`_camelCase` 私有字段。
- 使用文件顶部的 `using` 指令；不要使用 `this.` 前缀访问成员。
- 构造函数注入依赖的顺序应保持与 DI 容器注册顺序一致。
- 异步方法必须返回 `Task` / `Task<T>`，以 `Async` 后缀结尾。
- 禁止在领域服务中暴露 `DbContext` 或直接执行 SQL；所有数据访问必须通过仓储接口。
- 日期格式统一使用 `SubjectConstants.DateFormat`（`yyyy-MM-dd`）。
