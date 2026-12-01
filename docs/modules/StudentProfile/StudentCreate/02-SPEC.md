# StudentCreate — 详细需求规格 (SPEC)

## 功能概述和用户故事

**概述**：学生档案创建是学生管理的基础操作，通过 gRPC 接口接收创建请求，在领域服务层完成模型构建与校验，通过仓储接口持久化到 PostgreSQL，并在同一事务中写入用户关联映射。

**用户故事 1（管理员创建）**：作为管理员，我要为学生创建档案，输入姓名、年级和至少一个身份账户 ID；系统生成唯一 ID、设置创建时间、建立用户关联映射，并返回完整的学生档案信息。

## 功能要求清单（可独立测试）

- [x] FR-01 能创建学生档案，生成唯一 `Guid`，写入 `student_profile` 表。
- [x] FR-02 能同时创建学生与用户的关联映射，写入 `student_user_mapping` 表。
- [x] FR-03 姓名不能为空，否则返回 InvalidArgument 错误；姓名不超过 100 字符由数据库 MaxLength(100) 约束保证（非 gRPC 层校验）。
- [x] FR-04 年级必须为 1-12 之间的有效枚举值（Grade.Unspecified 无效），否则返回 InvalidArgument 错误。
- [x] FR-05 至少关联一个身份账户 ID，否则返回 InvalidArgument 错误。
- [x] FR-06 身份账户 ID 必须为合法 GUID 格式，非法格式返回 InvalidArgument 错误。
- [x] FR-07 创建成功后返回包含 ID、姓名、年级、关联用户列表、创建时间、更新时间的完整信息。
- [x] FR-08 学生档案与用户关联在同一事务中写入，确保数据一致性。

## 详细的验收标准（可自动验证）

- AC-FR-01：调用 `CreateAsync` 后，数据库中应插入一条记录，`Id != Guid.Empty`，`Name` 与入参一致，`CreatedAt` 接近当前时间（误差 < 5s），`UpdatedAt` 接近当前时间（误差 < 5s）。
- AC-FR-02：调用 `CreateAsync` 后，`student_user_mapping` 表中应插入与 `userIds` 数量相同的映射记录，每条记录的 `StudentId` 与学生档案 `Id` 一致。
- AC-FR-03：通过 gRPC 传入空姓名时，应抛出 `RpcException(StatusCode.InvalidArgument)`；超过 100 字符的姓名由数据库 MaxLength(100) 约束拒绝，非 gRPC 层 InvalidArgument 错误。
- AC-FR-04：通过 gRPC 传入 `Grade.Unspecified` 时，应抛出 `RpcException(StatusCode.InvalidArgument)`。
- AC-FR-05：通过 gRPC 传入空的 `identity_account_ids` 列表时，应抛出 `RpcException(StatusCode.InvalidArgument)`。
- AC-FR-06：通过 gRPC 传入非法 GUID 格式的 `identity_account_ids` 时，应抛出 `RpcException(StatusCode.InvalidArgument)` 并列出非法 ID。
- AC-FR-07：创建成功后 gRPC 返回的 `StudentDto` 应包含正确的 `id`、`name`、`grade`、`identity_account_ids`、`created_at`、`updated_at` 字段。
- AC-FR-08：若事务中映射写入失败，学生档案记录也应回滚，数据库中不存在任何新记录。

## 非功能需求

- **性能**：创建操作 P95 < 200ms。
- **安全**：仅管理员可创建学生档案（由上层 API 网关负责鉴权）；操作应记录审计日志。
- **可靠性**：使用 `IUnitOfWork.SaveChangesAsync` 事务保护，确保学生档案与用户关联的原子性写入。
- **可观测性**：关键错误（事务失败）应通过 `ILogger` 记录 Error 级别日志。

## 测试策略

- **覆盖率目标**：`StudentProfileDomainService.CreateAsync` 代码行覆盖率 ≥ 80%。
- **必须测试的错误路径**：空姓名、超长姓名、无效年级、空用户列表、非法 GUID 格式、事务失败。
- **测试环境要求**：使用 `xUnit + Moq` 进行单元测试；所有外部依赖（仓储、工作单元）均可替换。
- **禁止事项**：不得写入真实生产数据库；不得依赖时间戳做精确相等断言（应使用时间范围）。
