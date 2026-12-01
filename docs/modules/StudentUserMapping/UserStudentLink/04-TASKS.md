# UserStudentLink — 任务清单 (TASKS)

> 说明：本功能代码已实现完成，下列任务为 **代码评审与自动化验证** 任务。

```json
[
  {
    "id": "REVIEW-01",
    "depends_on": [],
    "action": "评审 StudentUserMappingModel.cs 字段与数据模型：确认 StudentId/UserId/IsDefault 的命名、默认值与文档语义与 SPEC 一致；确认 UserId 与 MaxLength(36) 约束一致。",
    "files": ["src/Domain/Models/StudentUserMappingModel.cs"],
    "acceptance": "代码阅读签名与注释一致；编译通过 dotnet build。",
    "notes": "模型字段必须与 StudentUserMappingRepository 中的映射保持严格一致。"
  },
  {
    "id": "REVIEW-02",
    "depends_on": [],
    "action": "评审 IStudentUserMappingRepository.cs 仓储接口：确认所有必需的 CRUD 与查询方法存在（Add/AddRange/Delete/GetByStudentId/GetByUserId/Exists/CountByStudentId/DeleteByStudentId/SetDefault/ClearDefaultByUserId/GetDefaultByUserId）。",
    "files": ["src/Domain/Repositories/IStudentUserMappingRepository.cs"],
    "acceptance": "dotnet build；接口与 StudentUserMappingRepository 实现一一对应。",
    "notes": "任何缺失方法都必须在实现中补齐或在评审结论中明确标注风险。"
  },
  {
    "id": "REVIEW-03",
    "depends_on": [],
    "action": "评审 StudentUserMappingRepository.cs 仓储实现：确认 Entity 到 Model 的映射正确；确认 GetByUserIdAsync 按 IsDefault 降序排列；确认 DeleteAsync 返回值语义正确。",
    "files": ["src/Database/Repositories/StudentUserMappingRepository.cs"],
    "acceptance": "编译通过；代码走查映射逻辑符合 SPEC。",
    "notes": "IsDefault 排序确保默认学生排在最前。"
  },
  {
    "id": "REVIEW-04",
    "depends_on": [],
    "action": "评审 StudentUserMappingEntity.cs 实体定义：确认复合主键 (student_id, user_id)、外键、MaxLength 约束与数据库 schema 一致。",
    "files": ["src/Database/Entities/StudentUserMappingEntity.cs"],
    "acceptance": "编译通过；实体定义与 SPEC 数据约束一致。",
    "notes": "复合主键顺序必须与数据库一致。"
  },
  {
    "id": "TEST-01",
    "depends_on": ["REVIEW-01", "REVIEW-02", "REVIEW-03"],
    "action": "执行关联主流程测试：关联用户到存在的学生，断言返回 true 且数据库存在对应记录。",
    "files": ["test/Services/StudentUserMappingDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentUserMappingDomainServiceTests.LinkUserAsync",
    "notes": "关联成功后应通过 SaveChangesAsync 持久化。"
  },
  {
    "id": "TEST-02",
    "depends_on": ["TEST-01"],
    "action": "执行关联幂等测试：对同一 (studentId, userId) 重复调用 LinkUserAsync，断言第二次返回 true 且数据库仅一条记录。",
    "files": ["test/Services/StudentUserMappingDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentUserMappingDomainServiceTests.LinkUserAsync_WhenAlreadyExists",
    "notes": "幂等是核心业务规则。"
  },
  {
    "id": "TEST-03",
    "depends_on": ["TEST-01"],
    "action": "执行学生不存在时关联测试：关联用户到不存在的学生，断言返回 false。",
    "files": ["test/Services/StudentUserMappingDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentUserMappingDomainServiceTests.LinkUserAsync_WhenStudentNotFound",
    "notes": "学生不存在是硬约束。"
  },
  {
    "id": "TEST-04",
    "depends_on": ["TEST-01"],
    "action": "执行解除关联测试：正常解除关联，断言返回 true 且记录被删除。",
    "files": ["test/Services/StudentUserMappingDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentUserMappingDomainServiceTests.UnlinkUserAsync",
    "notes": "解除后应通过 SaveChangesAsync 持久化。"
  },
  {
    "id": "TEST-05",
    "depends_on": ["TEST-04"],
    "action": "执行解除最后一个关联保护测试：当学生仅有一个关联用户时，断言 UnlinkUserAsync 返回 false。",
    "files": ["test/Services/StudentUserMappingDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentUserMappingDomainServiceTests.UnlinkUserAsync_WhenLastMapping",
    "notes": "防止孤儿记录是核心业务规则。"
  },
  {
    "id": "TEST-06",
    "depends_on": ["TEST-01"],
    "action": "执行查询测试：GetUserIdsByStudentIdAsync 返回正确的用户ID列表；GetStudentsByUserIdAsync 返回正确的学生列表且每个学生携带 UserIds 和 IsDefault。",
    "files": ["test/Services/StudentUserMappingDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentUserMappingDomainServiceTests.GetUserIdsByStudentIdAsync --filter FullyQualifiedName~StudentUserMappingDomainServiceTests.GetStudentsByUserIdAsync",
    "notes": "查询结果必须包含完整的关联信息。"
  },
  {
    "id": "TEST-07",
    "depends_on": ["TEST-01"],
    "action": "执行设置默认学生测试：设置默认后 IsDefault=true；再设置另一个为默认后，旧的 IsDefault=false。",
    "files": ["test/Services/StudentUserMappingDomainServiceTests.cs"],
    "acceptance": "dotnet test --filter FullyQualifiedName~StudentUserMappingDomainServiceTests.SetDefaultStudentAsync",
    "notes": "同一用户只能有一个默认学生。"
  },
  {
    "id": "BUILD-01",
    "depends_on": ["TEST-01", "TEST-02", "TEST-03", "TEST-04", "TEST-05", "TEST-06", "TEST-07"],
    "action": "在 Release 配置下编译解决方案并运行所有测试，打印覆盖率摘要。",
    "files": ["src/services/ruoyu.student/*.sln", "src/services/ruoyu.student/src/**/*.cs", "src/services/ruoyu.student/test/**/*.cs"],
    "acceptance": "dotnet test --configuration Release --filter FullyQualifiedName~StudentUserMapping",
    "notes": "必须零警告，无测试失败。"
  }
]
```
