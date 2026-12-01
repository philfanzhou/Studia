# StudentQuery — 任务清单 (TASKS)

> 说明：本功能代码已实现完成，下列任务为 **代码评审与自动化验证** 任务。

```json
[
  {
    "id": "REVIEW-01",
    "depends_on": [],
    "action": "评审 StudentProfileDomainService.cs 中 GetByIdAsync 和 ListAsync 方法：确认 GetByIdAsync 填充 UserIds 逻辑、ListAsync 对每条记录填充 UserIds 逻辑与 SPEC 一致。",
    "files": ["src/Domain/Services/StudentProfileDomainService.cs"],
    "acceptance": "代码阅读签名与注释一致；编译通过 dotnet build。",
    "notes": "ListAsync 中对每条记录单独查询 UserIds 可能存在 N+1 问题，评审时需关注。"
  },
  {
    "id": "REVIEW-02",
    "depends_on": [],
    "action": "评审 StudentProfileRepository.cs 中 ListAsync 方法：确认姓名模糊搜索使用 Contains、年级精确筛选、排序按 CreatedAt 倒序、分页使用 Skip/Take。",
    "files": ["src/Database/Repositories/StudentProfileRepository.cs"],
    "acceptance": "编译通过；SQL 日志确认查询效率。",
    "notes": "姓名搜索的 Contains 在 PostgreSQL 中翻译为 ILIKE，需确认大小写行为。"
  },
  {
    "id": "REVIEW-03",
    "depends_on": [],
    "action": "评审 StudentManagementGrpcServiceImpl.cs 中 GetStudent 和 ListStudents 方法：确认参数校验、分页修正逻辑（page/pageSize 边界处理）、Grade.Unspecified 转换为 null。",
    "files": ["src/Service/StudentManagementGrpcServiceImpl.cs"],
    "acceptance": "编译通过；所有边界场景均有覆盖。",
    "notes": "pageSize 默认 20，最大 100。"
  },
  {
    "id": "TEST-01",
    "depends_on": ["REVIEW-01", "REVIEW-02", "REVIEW-03"],
    "action": "执行单条查询测试：查询已存在的学生，断言返回的 Model 包含正确的 UserIds 列表。",
    "files": ["test/Services/StudentProfileDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentProfileDomainServiceTests.GetByIdAsync",
    "notes": "UserIds 必须从映射表查询填充。"
  },
  {
    "id": "TEST-02",
    "depends_on": ["TEST-01"],
    "action": "执行学生不存在测试：查询不存在的 ID，断言返回 null；gRPC 层抛出 RpcException(StatusCode.NotFound)。",
    "files": ["test/Services/StudentProfileDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~GetByIdAsync_WhenStudentNotFound",
    "notes": ""
  },
  {
    "id": "TEST-03",
    "depends_on": ["TEST-01"],
    "action": "执行列表查询测试：创建多条学生记录，按年级筛选和分页查询，断言结果按 CreatedAt 倒序、TotalCount 正确、分页参数修正。",
    "files": ["test/Services/StudentProfileDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentProfileDomainServiceTests.ListAsync",
    "notes": "page=0 应修正为 1，pageSize=200 应修正为 100。"
  },
  {
    "id": "TEST-04",
    "depends_on": ["TEST-01"],
    "action": "执行 gRPC 参数校验测试：传入非法 GUID 格式的学生 ID，断言抛出 RpcException(StatusCode.InvalidArgument)。",
    "files": ["test/Services/StudentManagementGrpcServiceImplTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~GetStudent_InvalidArgument",
    "notes": ""
  },
  {
    "id": "BUILD-01",
    "depends_on": ["TEST-01", "TEST-02", "TEST-03", "TEST-04"],
    "action": "在 Release 配置下编译解决方案并运行所有测试，打印覆盖率摘要。",
    "files": ["src/services/ruoyu.student/*.sln", "src/services/ruoyu.student/src/**/*.cs", "src/services/ruoyu.student/test/**/*.cs"],
    "acceptance": "dotnet test --configuration Release --filter FullyQualifiedName~StudentProfile",
    "notes": "必须零警告，无测试失败。"
  }
]
```
