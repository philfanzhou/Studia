# OpenSubjectSet — 约定与规范 (CONVENTIONS)

## 命名约定

- **命名空间**：领域代码使用 `Ruoyu.Study.Student.Domain.*`；数据库层使用 `Ruoyu.Study.Student.Database.*`。
- **类名**：领域服务采用 `XxxDomainService`；模型采用 `XxxModel`；仓储接口采用 `IXxxRepository`；仓储实现采用 `XxxRepository`；实体采用 `XxxEntity`。
- **方法名**：动词开头，遵循 `[动词][名词][Async]`，如 `SetStudentSubjectsAsync`、`ClearStudentSubjectsAsync`、`UpsertBatchAsync`。
- **字段**：私有依赖注入字段采用 `_camelCase` 下划线前缀（如 `_repository`、`_openSubjectService`、`_unitOfWork`）。
- **数据库**：表名 `student_open_subjects` 小写蛇形；时间列 `created_at`、`updated_at`；日期列 `open_start_date`、`open_end_date`。

## 日志和安全要求

- **禁止记录敏感信息**：不得在日志中记录学生姓名、手机号等身份信息；`studentId` 仅在错误上下文中记录。
- **日志级别**：
  - `Information`：关键写入操作（可选）。
  - `Warning`：非致命错误。
  - `Error`：事务失败、数据库写入失败。必须包含 `StudentId` 结构化属性以便排查。
- **错误消息**：对外返回的 gRPC 错误消息不应包含内部异常堆栈或数据库细节，应提供面向用户的简短描述（如 `"Invalid subject value: 10"`、`"End date cannot be before start date"`）。

## 错误消息格式约定

| 场景 | 消息文本（英文） |
| --- | --- |
| student_id 格式无效 | `"Invalid student_id format"` |
| 科目编号越界 | `"Invalid subject value: {value}"` |
| 日期格式非法 | `"Invalid start date: {value}"` / `"Invalid end date: {value}"` |
| 结束日期早于开始日期 | `"End date cannot be before start date"` |

> 注：领域服务内部 `throw` 原始异常时应保留异常类型与消息，由上层 gRPC 中间件统一转换为用户可见响应。

## 测试工具要求

- **框架**：`xUnit` 2.x。
- **Mock**：`Moq` 4.x；仓储接口和 `IUnitOfWork` 必须通过 Mock 替换，不得在测试中访问真实数据库。
- **断言风格**：使用 xUnit 内置 `Assert.Equal/NotEqual/True/False/NotNull/Null`。
- **异步**：测试方法必须为 `async Task`，使用 `await` 调用被测代码；禁止 `Task.Wait()` / `.Result`。
- **测试命名**：`[被测方法]_[场景]_[预期行为]`，如 `SetStudentSubjectsAsync_ShouldCallUpsertBatch`。
- **确定性**：时间字段仅做范围断言；GUID 只断言不等于 `Guid.Empty`。

## 代码风格

- 遵循项目现有 C# 风格：`PascalCase` 命名空间、类名、方法名、公共字段；`_camelCase` 私有字段。
- 使用文件顶部的 `using` 指令；不要使用 `this.` 前缀访问成员。
- 构造函数注入依赖的顺序应保持与 DI 容器注册顺序一致。
- 异步方法必须返回 `Task` / `Task<T>`，以 `Async` 后缀结尾。
- 禁止在领域服务中暴露 `DbContext` 或直接执行 SQL；所有数据访问必须通过仓储接口。
- 科目范围校验当前硬编码为 `item.Subject < 1 || item.Subject > 9`，值与 `SubjectConstants.MinValue` / `SubjectConstants.MaxValue` 一致；建议后续重构为引用常量。
- 日期格式统一使用 `SubjectConstants.DateFormat`（`yyyy-MM-dd`）。
- 事务由 gRPC 服务层调用 `IUnitOfWork.SaveChangesAsync` 提交，领域服务不自行提交。
