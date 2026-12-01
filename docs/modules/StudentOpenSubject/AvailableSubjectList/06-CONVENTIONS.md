# AvailableSubjectList — 约定与规范 (CONVENTIONS)

## 命名约定

- **命名空间**：gRPC 服务层使用 `Ruoyu.Study.Student.Service`；Proto 命名空间使用 `Ruoyu.Study.Student.Contract.Protos`。
- **枚举命名**：Proto 枚举使用 `UPPER_SNAKE_CASE`（如 `CHINESE`、`MATHEMATICS`）；C# 映射为 PascalCase。
- **消息命名**：Proto 消息使用 PascalCase（如 `SubjectOption`、`AvailableSubjectsResponse`）。
- **字段命名**：Proto 字段使用 `snake_case`（如 `display_name`）；C# 映射为 PascalCase（如 `DisplayName`）。

## 日志和安全要求

- **日志**：本功能为纯内存操作，无需日志记录。
- **安全**：所有已认证用户可查询；科目列表为系统级配置，无数据权限限制。

## 错误消息格式约定

本功能无错误路径。

## 测试工具要求

- **框架**：`xUnit` 2.x。
- **Mock**：无需 Mock（无外部依赖）。
- **断言风格**：使用 xUnit 内置 `Assert.Equal/True/NotEmpty`。
- **测试命名**：`[被测方法]_[场景]_[预期行为]`，如 `GetAvailableSubjects_ShouldReturnNineSubjects`。

## 代码风格

- 遵循项目现有 C# 风格：`PascalCase` 类名、方法名、公共字段。
- 科目硬编码值应与 `SubjectConstants` 和 proto `Subject` 枚举保持一致。
- 使用 `Task.FromResult` 返回同步结果，避免不必要的 `async` 状态机。
- 科目列表顺序按 `value` 升序排列（1–9）。
