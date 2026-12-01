# OpenSubjectQuery — 任务清单 (TASKS)

> 说明：本功能代码已实现完成，下列任务为 **代码评审与自动化验证** 任务。

```json
[
  {
    "id": "REVIEW-01",
    "depends_on": [],
    "action": "评审 StudentOpenSubjectModel.cs 字段与数据模型：确认 Id/StudentId/Subject/OpenStartDate/OpenEndDate/CreatedAt/UpdatedAt 的命名、默认值与文档语义与 SPEC 一致；确认 IsActiveOn 方法的日期边界逻辑正确（含等号判断）。",
    "files": ["src/Domain/Models/StudentOpenSubjectModel.cs"],
    "acceptance": "代码阅读签名与注释一致；编译通过 dotnet build。",
    "notes": "IsActiveOn 的边界条件：date == OpenStartDate 应返回 true，date == OpenEndDate 应返回 true。"
  },
  {
    "id": "REVIEW-02",
    "depends_on": [],
    "action": "评审 IStudentOpenSubjectRepository.cs 仓储接口：确认 GetByStudentIdAsync 和 GetActiveByStudentIdAsync 方法签名与文档一致。",
    "files": ["src/Domain/Repositories/IStudentOpenSubjectRepository.cs"],
    "acceptance": "dotnet build；接口与 StudentOpenSubjectRepository 实现一一对应。",
    "notes": ""
  },
  {
    "id": "REVIEW-03",
    "depends_on": [],
    "action": "评审 StudentOpenSubjectRepository.cs 仓储实现：确认 GetByStudentIdAsync 按 Subject 升序排列；确认 GetActiveByStudentIdAsync 的日期过滤逻辑（OpenStartDate <= currentDate AND (OpenEndDate IS NULL OR OpenEndDate >= currentDate)）与 SPEC 一致。",
    "files": ["src/Database/Repositories/StudentOpenSubjectRepository.cs"],
    "acceptance": "编译通过；代码走查 SQL 过滤条件符合 SPEC。",
    "notes": ""
  },
  {
    "id": "REVIEW-04",
    "depends_on": [],
    "action": "评审 StudentManagementGrpcServiceImpl.cs 中 GetStudentOpenSubjects 方法：确认 student_id 格式校验、active_only 分支、DTO 映射（日期格式 yyyy-MM-dd、OpenEndDate NULL 时空字符串、IsActive 计算）与 SPEC 一致。",
    "files": ["src/Service/StudentManagementGrpcServiceImpl.cs"],
    "acceptance": "编译通过；代码走查与 SPEC AC-FR-01~05 一致。",
    "notes": "日期格式使用 SubjectConstants.DateFormat。"
  },
  {
    "id": "TEST-01",
    "depends_on": ["REVIEW-01", "REVIEW-02", "REVIEW-03", "REVIEW-04"],
    "action": "执行全量查询测试：mock 仓储返回 3 条记录，调用 GetStudentOpenSubjects(studentId, active_only=false)，断言返回 3 条且按 subject 升序。",
    "files": ["test/Services/StudentOpenSubjectDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentOpenSubjectDomainServiceTests",
    "notes": ""
  },
  {
    "id": "TEST-02",
    "depends_on": ["TEST-01"],
    "action": "执行 active_only 过滤测试：mock 仓储返回含已过期和未过期的记录，调用 GetActiveSubjectsAsync(studentId, currentDate)，断言仅返回生效中的科目。",
    "files": ["test/Services/StudentOpenSubjectDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentOpenSubjectDomainServiceTests.GetActiveSubjectsAsync",
    "notes": "需覆盖 OpenEndDate 为 NULL（永久有效）的场景。"
  },
  {
    "id": "TEST-03",
    "depends_on": ["TEST-01"],
    "action": "执行空结果测试：mock 仓储返回空列表，断言返回空列表不报错。",
    "files": ["test/Services/StudentOpenSubjectDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentOpenSubjectDomainServiceTests.GetAllSubjectsAsync",
    "notes": ""
  },
  {
    "id": "TEST-04",
    "depends_on": ["TEST-01"],
    "action": "执行 IsActiveOn 边界测试：date == OpenStartDate 返回 true，date == OpenEndDate 返回 true，date < OpenStartDate 返回 false，date > OpenEndDate 返回 false，OpenEndDate 为 NULL 时任意日期均返回 true。",
    "files": ["test/Services/StudentOpenSubjectDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentOpenSubjectModelTests.IsActiveOn",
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
