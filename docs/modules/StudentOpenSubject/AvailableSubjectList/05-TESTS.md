# AvailableSubjectList — 测试计划 (TESTS)

测试工具：`xUnit`。现有测试文件：`test/Services/StudentOpenSubjectDomainServiceTests.cs`。

## 单元测试 — Given-When-Then 格式

### UT-01 返回值完整性（验证 SPEC FR-01/FR-02）

- **Given**：一个 `StudentManagementGrpcServiceImpl` 实例。
- **When**：调用 `GetAvailableSubjects(new Empty(), context)`。
- **Then**：`result.Subjects.Count == 9`；每个 `SubjectOption` 的 `value`、`name`、`display_name` 与 SPEC 科目枚举表一致。

### UT-02 科目值范围（验证 SPEC FR-02）

- **Given**：同上。
- **When**：调用 `GetAvailableSubjects(new Empty(), context)`。
- **Then**：所有 `value` 在 1–9 范围内；所有 `name` 非空且为大写英文字母；所有 `display_name` 非空且为中文。

### UT-03 无数据库依赖（验证 SPEC FR-03）

- **Given**：构造 `StudentManagementGrpcServiceImpl` 时不依赖任何开放科目仓储。
- **When**：调用 `GetAvailableSubjects`。
- **Then**：方法正常返回，不调用任何仓储方法。

### UT-04 同步返回（验证 SPEC FR-04）

- **Given**：同上。
- **When**：调用 `GetAvailableSubjects`。
- **Then**：返回的 `Task` 已完成（`IsCompleted == true`），无异步等待。

## 边界和异常测试

- EX-01 无输入参数，不存在异常路径。

## 现有测试映射（到 SPEC 功能要求）

| 测试方法 | 验证 SPEC 项 |
| --- | --- |
| `GetAvailableSubjects_ShouldReturnNineSubjects` | FR-01, FR-02 |
| `GetAvailableSubjects_ValuesShouldBeInRange` | FR-02 |
| `GetAvailableSubjects_ShouldNotAccessDatabase` | FR-03 |
