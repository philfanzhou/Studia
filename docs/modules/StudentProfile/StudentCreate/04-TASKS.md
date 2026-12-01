# StudentCreate — 任务清单 (TASKS)

> 说明：本功能代码已实现完成，下列任务为 **代码评审与自动化验证** 任务。

```json
[
  {
    "id": "REVIEW-01",
    "depends_on": [],
    "action": "评审 StudentProfileModel.cs 与 StudentUserMappingModel.cs 字段与数据模型：确认 Name/Grade/CreatedAt/UpdatedAt/UserIds 的命名、默认值与文档语义与 SPEC 一致；确认 Grade 枚举值 1-12 与 proto 定义一致。",
    "files": ["src/Domain/Models/StudentProfileModel.cs", "src/Domain/Models/StudentUserMappingModel.cs", "src/Domain/Models/Grade.cs"],
    "acceptance": "代码阅读签名与注释一致；编译通过 dotnet build。",
    "notes": "模型字段必须与 StudentProfileRepository 中的映射保持严格一致。"
  },
  {
    "id": "REVIEW-02",
    "depends_on": [],
    "action": "评审 IStudentProfileRepository.cs 与 IStudentUserMappingRepository.cs 仓储接口：确认 AddAsync/AddRangeAsync 方法存在且签名正确。",
    "files": ["src/Domain/Repositories/IStudentProfileRepository.cs", "src/Domain/Repositories/IStudentUserMappingRepository.cs"],
    "acceptance": "dotnet build；接口与实现一一对应。",
    "notes": "任何缺失方法都必须在实现中补齐或在评审结论中明确标注风险。"
  },
  {
    "id": "REVIEW-03",
    "depends_on": [],
    "action": "评审 StudentProfileEntity.cs 实体：确认 Name 的 MaxLength(100) 约束、UpdatedAt 的 ConcurrencyCheck 标注、表名 student_profile 与列名映射。",
    "files": ["src/Database/Entities/StudentProfileEntity.cs"],
    "acceptance": "编译通过；实体字段与数据库列名、约束一致。",
    "notes": "ConcurrencyCheck 是乐观并发控制的基础，必须保留。"
  },
  {
    "id": "REVIEW-04",
    "depends_on": [],
    "action": "评审 StudentManagementGrpcServiceImpl.cs 中 CreateStudent 方法：确认参数校验逻辑（姓名非空、年级非 Unspecified、至少一个 ID、GUID 格式校验）与 SPEC 一致。",
    "files": ["src/Service/StudentManagementGrpcServiceImpl.cs"],
    "acceptance": "编译通过；所有 InvalidArgument 场景均有覆盖。",
    "notes": "GUID 格式校验必须列出所有非法 ID。"
  },
  {
    "id": "TEST-01",
    "depends_on": ["REVIEW-01", "REVIEW-02", "REVIEW-03", "REVIEW-04"],
    "action": "执行创建主流程测试：使用有效参数创建学生档案，断言返回的 Model.Id != Guid.Empty、Name 一致、Grade 一致、UserIds 数量正确、CreatedAt/UpdatedAt 接近当前时间（±5s）。",
    "files": ["test/Services/StudentProfileDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentProfileDomainServiceTests.CreateAsync",
    "notes": "事务提交后仓储应收到 AddAsync 和 AddRangeAsync 调用。"
  },
  {
    "id": "TEST-02",
    "depends_on": ["TEST-01"],
    "action": "执行参数校验测试：通过 gRPC 层传入空姓名、Grade.Unspecified、空 identity_account_ids、非法 GUID 格式，断言均抛出 RpcException(StatusCode.InvalidArgument)。",
    "files": ["test/Services/StudentManagementGrpcServiceImplTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~CreateStudent_InvalidArgument",
    "notes": "非法 GUID 应在错误消息中列出具体的非法 ID。"
  },
  {
    "id": "TEST-03",
    "depends_on": ["TEST-01"],
    "action": "执行事务一致性测试：模拟 SaveChangesAsync 抛出异常，断言学生档案和用户关联均未写入数据库。",
    "files": ["test/Services/StudentProfileDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~CreateAsync_TransactionFailure",
    "notes": "事务回滚是数据一致性的关键保障。"
  },
  {
    "id": "BUILD-01",
    "depends_on": ["TEST-01", "TEST-02", "TEST-03"],
    "action": "在 Release 配置下编译解决方案并运行所有测试，打印覆盖率摘要。",
    "files": ["src/services/ruoyu.student/*.sln", "src/services/ruoyu.student/src/**/*.cs", "src/services/ruoyu.student/test/**/*.cs"],
    "acceptance": "dotnet test --configuration Release --filter FullyQualifiedName~StudentProfile",
    "notes": "必须零警告，无测试失败。"
  }
]
```
