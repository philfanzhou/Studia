# StudentUpdate — 详细需求规格 (SPEC)

## 功能概述和用户故事

**概述**：学生档案更新与删除允许管理员修改已有学生的姓名、年级，可选替换关联的身份账户列表，或删除学生档案及其关联映射。更新操作使用 `updated_at` 字段实现乐观并发控制，确保并发更新时数据一致性。删除操作先删除关联映射再删除档案，在同一事务中完成。

**用户故事 1（管理员更新信息）**：作为管理员，我要修改学生的姓名或年级，系统先检查学生是否存在，然后更新字段并刷新 `updated_at` 时间戳；若其他管理员在我读取后修改了同一条记录，我的更新应因并发冲突而失败。

**用户故事 2（管理员替换关联）**：作为管理员，我要替换学生关联的身份账户列表，系统在同一事务中删除旧关联并写入新关联，确保数据一致性。

**用户故事 3（管理员删除档案）**：作为管理员，我要删除不再需要的学生档案，系统在同一事务中先删除关联的用户映射再删除档案本身，确保数据一致性；若学生不存在则返回失败。

## 功能要求清单（可独立测试）

- [x] FR-01 能更新学生档案的姓名和年级，刷新 `updated_at` 时间戳。
- [x] FR-02 学生 ID 不存在时返回 `false`。
- [x] FR-03 若提供用户 ID 列表，则替换现有关联映射（先删后增）。
- [x] FR-04 用户 ID 列表替换在同一事务中完成，确保原子性。
- [x] FR-05 使用 `updated_at` 的 `[ConcurrencyCheck]` 实现乐观并发控制，冲突时抛出 `DbUpdateConcurrencyException`。
- [x] FR-06 gRPC 层校验（UpdateStudent）：学生 ID 必须为合法 GUID 格式、姓名不能为空、Grade 不能为 Unspecified（与 CreateStudent 一致）、身份账户 ID（若提供且数量 > 0）必须为合法 GUID 格式。姓名长度 ≤ 100 由数据库 MaxLength(100) 约束保证，非 gRPC 层校验。
- [x] FR-07 能删除学生档案，先删除关联的用户映射，再删除档案本身。
- [x] FR-08 删除操作在同一事务中完成，确保映射和档案的原子性删除。
- [x] FR-09 学生 ID 不存在时删除返回 `false`。
- [x] FR-10 gRPC 层校验（DeleteStudent）：学生 ID 必须为合法 GUID 格式。

## 详细的验收标准（可自动验证）

- AC-FR-01：调用 `UpdateAsync` 后，数据库中对应记录的 `Name` 和 `Grade` 被更新，`UpdatedAt` 接近当前时间（±5s）。
- AC-FR-02：对不存在的 ID 调用 `UpdateAsync` 返回 `false`；gRPC 层返回 `BoolResponse { Success = false, ErrorMessage = "Student not found" }`。
- AC-FR-03：提供 `userIds` 参数时，旧的 `student_user_mapping` 记录被删除，新的映射被写入，数量与 `userIds` 一致。
- AC-FR-04：若事务中映射写入失败，档案更新和关联变更均应回滚。
- AC-FR-05：两个并发更新使用不同的 `updated_at` 值时，后提交的应抛出 `DbUpdateConcurrencyException`。
- AC-FR-06：gRPC 传入非法 GUID 格式的学生 ID 或身份账户 ID 时，应抛出 `RpcException(StatusCode.InvalidArgument)`。
- AC-FR-07：调用 `DeleteAsync` 后，`student_user_mapping` 表中该学生的映射记录被删除，`student_profile` 表中该学生档案被删除。
- AC-FR-08：若事务中档案删除失败，映射删除也应回滚。
- AC-FR-09：对不存在的 ID 调用 `DeleteAsync` 返回 `false`；gRPC 层返回 `BoolResponse { Success = false, ErrorMessage = "Student not found" }`。
- AC-FR-10：gRPC 传入非法 GUID 格式的学生 ID 时，应抛出 `RpcException(StatusCode.InvalidArgument)`。

## 非功能需求

- **性能**：更新操作 P95 < 200ms；删除操作 P95 < 200ms。
- **安全**：仅管理员可更新学生档案（由上层 API 网关负责鉴权）；更新操作应记录审计日志。
- **可靠性**：使用 `IUnitOfWork.SaveChangesAsync` 事务保护，确保档案更新/删除与关联操作的原子性。
- **可观测性**：关键错误（事务失败、并发冲突）应通过 `ILogger` 记录 Error 级别日志。

## 测试策略

- **覆盖率目标**：`StudentProfileDomainService.UpdateAsync` 和 `DeleteAsync` 代码行覆盖率 ≥ 80%。
- **必须测试的错误路径**：学生不存在、事务失败、并发冲突、非法 GUID 格式、空姓名。
- **测试环境要求**：使用 `xUnit + Moq` 进行单元测试；所有外部依赖（仓储、工作单元）均可替换。
- **禁止事项**：不得写入真实生产数据库；不得依赖时间戳做精确相等断言。
