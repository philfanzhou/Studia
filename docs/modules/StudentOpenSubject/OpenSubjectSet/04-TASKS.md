# OpenSubjectSet — 任务清单 (TASKS)

> 说明：本功能代码已实现完成，下列任务为 **代码评审与自动化验证** 任务。

```json
[
  {
    "id": "REVIEW-01",
    "depends_on": [],
    "action": "评审 StudentOpenSubjectModel.cs 字段与数据模型：确认 Id/StudentId/Subject/OpenStartDate/OpenEndDate/CreatedAt/UpdatedAt 的命名、默认值与文档语义与 SPEC 一致。",
    "files": ["src/Domain/Models/StudentOpenSubjectModel.cs"],
    "acceptance": "代码阅读签名与注释一致；编译通过 dotnet build。",
    "notes": ""
  },
  {
    "id": "REVIEW-02",
    "depends_on": [],
    "action": "评审 IStudentOpenSubjectRepository.cs 仓储接口：确认 UpsertBatchAsync 和 DeleteByStudentIdAsync 方法签名与文档一致。",
    "files": ["src/Domain/Repositories/IStudentOpenSubjectRepository.cs"],
    "acceptance": "dotnet build；接口与 StudentOpenSubjectRepository 实现一一对应。",
    "notes": ""
  },
  {
    "id": "REVIEW-03",
    "depends_on": [],
    "action": "评审 StudentOpenSubjectRepository.cs 仓储实现：确认 UpsertBatchAsync 采用先删后插策略；确认 DeleteByStudentIdAsync 正确删除所有记录；确认新记录的 Id/CreatedAt/UpdatedAt 自动生成。",
    "files": ["src/Database/Repositories/StudentOpenSubjectRepository.cs"],
    "acceptance": "编译通过；代码走查与 SPEC AC-FR-01~02 一致。",
    "notes": "UpsertBatchAsync 当前实现为先删后插，需确认事务由调用方 SaveChangesAsync 保证。"
  },
  {
    "id": "REVIEW-04",
    "depends_on": [],
    "action": "评审 StudentManagementGrpcServiceImpl.cs 中 SetStudentOpenSubjects 方法：确认 student_id 格式校验、空列表清空分支、科目范围校验(1-9)、日期格式校验、日期逻辑校验(endDate >= startDate)、SaveChangesAsync 调用与 SPEC 一致。",
    "files": ["src/Service/StudentManagementGrpcServiceImpl.cs"],
    "acceptance": "编译通过；代码走查与 SPEC AC-FR-03~08 一致。",
    "notes": "科目范围当前硬编码为 1-9，值与 SubjectConstants.MinValue/MaxValue 一致。"
  },
  {
    "id": "TEST-01",
    "depends_on": ["REVIEW-01", "REVIEW-02", "REVIEW-03", "REVIEW-04"],
    "action": "执行批量设置测试：mock 仓储，调用 SetStudentSubjectsAsync(studentId, subjects)，断言仓储的 UpsertBatchAsync 被调用且传入的模型列表与入参一致。",
    "files": ["test/Services/StudentOpenSubjectDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentOpenSubjectDomainServiceTests.SetStudentSubjectsAsync",
    "notes": ""
  },
  {
    "id": "TEST-02",
    "depends_on": ["TEST-01"],
    "action": "执行清空科目测试：调用 ClearStudentSubjectsAsync(studentId)，断言仓储的 DeleteByStudentIdAsync 被调用。",
    "files": ["test/Services/StudentOpenSubjectDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentOpenSubjectDomainServiceTests.ClearStudentSubjectsAsync",
    "notes": ""
  },
  {
    "id": "TEST-03",
    "depends_on": ["TEST-01"],
    "action": "执行 gRPC 层参数校验测试：传入无效 student_id、科目越界(0/10)、非法日期、endDate<startDate，断言均抛出 RpcException(InvalidArgument)。",
    "files": ["test/Services/StudentOpenSubjectDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentOpenSubjectDomainServiceTests.SetStudentOpenSubjects_Invalid",
    "notes": ""
  },
  {
    "id": "TEST-04",
    "depends_on": ["TEST-01"],
    "action": "执行空列表清空测试：传入空 subjects 列表，断言调用 ClearStudentSubjectsAsync 且返回 Success=true。",
    "files": ["test/Services/StudentOpenSubjectDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentOpenSubjectDomainServiceTests.SetStudentOpenSubjects_EmptyList",
    "notes": ""
  },
  {
    "id": "BUILD-01",
    "depends_on": ["TEST-01", "TEST-02", "TEST-03", "TEST-04"],
    "action": "在 Release 配置下编译解决方案并运行所有测试。",
    "files": ["src/services/ruoyu.student/*.sln", "src/services/ruoyu.student/src/**/*.cs", "src/services/ruoyu.student/test/**/*.cs"],
    "acceptance": "dotnet test --configuration Release --filter FullyQualifiedName~StudentOpenSubject",
    "notes": "必须零警告，无测试失败。"
  }
]
```
