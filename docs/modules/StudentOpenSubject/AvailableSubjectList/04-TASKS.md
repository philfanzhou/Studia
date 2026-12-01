# AvailableSubjectList — 任务清单 (TASKS)

> 说明：本功能代码已实现完成，下列任务为 **代码评审与自动化验证** 任务。

```json
[
  {
    "id": "REVIEW-01",
    "depends_on": [],
    "action": "评审 StudentManagementGrpcServiceImpl.cs 中 GetAvailableSubjects 方法：确认返回 9 个科目选项，每个选项的 value/name/display_name 与 SPEC 科目枚举定义一致；确认使用 Task.FromResult 同步返回。",
    "files": ["src/Service/StudentManagementGrpcServiceImpl.cs"],
    "acceptance": "代码阅读与 SPEC 科目枚举表一致；编译通过 dotnet build。",
    "notes": "科目定义应与 SubjectConstants.cs 和 proto Subject 枚举保持一致。"
  },
  {
    "id": "REVIEW-02",
    "depends_on": [],
    "action": "评审 student.proto 中 Subject 枚举定义：确认枚举值 1-9 与 SPEC 科目枚举表一致；确认 SubjectOption 和 AvailableSubjectsResponse 消息定义与文档一致。",
    "files": ["src/Contract/Protos/student.proto"],
    "acceptance": "编译通过；proto 定义与 SPEC 一致。",
    "notes": ""
  },
  {
    "id": "TEST-01",
    "depends_on": ["REVIEW-01", "REVIEW-02"],
    "action": "执行返回值完整性测试：调用 GetAvailableSubjects(Empty)，断言返回 9 个科目选项，每个选项的 value/name/display_name 与预期一致。",
    "files": ["test/Services/StudentOpenSubjectDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentOpenSubjectDomainServiceTests.GetAvailableSubjects",
    "notes": ""
  },
  {
    "id": "TEST-02",
    "depends_on": ["TEST-01"],
    "action": "执行科目值范围测试：断言所有 value 在 1-9 范围内，name 非空，display_name 非空。",
    "files": ["test/Services/StudentOpenSubjectDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentOpenSubjectDomainServiceTests.GetAvailableSubjects_ValueRange",
    "notes": ""
  },
  {
    "id": "BUILD-01",
    "depends_on": ["TEST-01", "TEST-02"],
    "action": "在 Release 配置下编译解决方案并运行所有测试。",
    "files": ["src/services/ruoyu.student/*.sln", "src/services/ruoyu.student/src/**/*.cs", "src/services/ruoyu.student/test/**/*.cs"],
    "acceptance": "dotnet test --configuration Release --filter FullyQualifiedName~StudentOpenSubject",
    "notes": "必须零警告，无测试失败。"
  }
]
```
