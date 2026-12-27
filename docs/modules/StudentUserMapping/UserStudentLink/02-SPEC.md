# UserStudentLink — 详细需求规格 (SPEC)

## 功能概述和用户故事

**概述**：用户学生关联管理是学生端核心归属关系能力，覆盖关联建立、关联解除、双向查询与默认标记设置。本模块是领域服务层的核心组件，其下依赖仓储接口与学生档案仓储。

**用户故事 1（关联用户）**：作为管理员，我要将一个用户关联到指定学生，系统会自动判断学生是否存在、关联是否已存在；若学生不存在则拒绝操作；若关联已存在则幂等返回成功；否则创建新关联并持久化。

**用户故事 2（解除关联）**：作为管理员，我要解除某个用户与学生的关联，系统会检查该学生是否只剩一个用户关联；若是则拒绝操作以防止孤儿记录；否则删除关联并持久化。

## 功能要求清单（可独立测试）

- [x] FR-01 能关联用户到学生，要求学生必须存在，否则返回 false。
- [x] FR-02 关联已存在时幂等返回 true，不重复插入。
- [x] FR-03 能解除用户与学生的关联，要求关联必须存在（学生不存在时也返回 false），否则返回 false。
- [x] FR-04 解除关联时至少保留一个用户关联（count <= 1 时拒绝解除）。
- [x] FR-05 能查询学生下的所有关联用户ID列表。
- [x] FR-06 能查询用户下的所有关联学生列表，每个学生携带其全部关联用户ID及默认标记。
- [x] FR-07 能设置用户的默认学生，设置时自动清除该用户之前的默认标记。
- [x] FR-08 查询用户下的学生列表时，默认学生排在最前。

## 详细的验收标准（可自动验证）

- AC-FR-01：调用 `LinkUserAsync(studentId, userId)` 时，若 `studentId` 对应的学生不存在，返回 `false`；数据库中不应新增记录。
- AC-FR-02：对同一 `(studentId, userId)` 重复调用 `LinkUserAsync`，第二次返回 `true`；数据库中仅存在一条记录。
- AC-FR-03：调用 `UnlinkUserAsync(studentId, userId)` 时，若关联不存在，返回 `false`；数据库不变。
- AC-FR-04：当学生仅有一个关联用户时，调用 `UnlinkUserAsync` 返回 `false`；关联记录仍存在。
- AC-FR-05：调用 `GetUserIdsByStudentIdAsync(studentId)` 返回所有关联的 `UserId` 列表；无关联时返回空列表。
- AC-FR-06：调用 `GetStudentsByUserIdAsync(userId)` 返回学生档案列表，每个档案的 `UserIds` 包含该学生的所有关联用户，`IsDefault` 反映当前映射的默认标记。
- AC-FR-07：先设置 `(studentA, user1)` 为默认，再设置 `(studentB, user1)` 为默认后，`(studentA, user1)` 的 `IsDefault` 应为 `false`，`(studentB, user1)` 的 `IsDefault` 应为 `true`。
- AC-FR-08 — `GetProfilesByUserIdAsync` orders linked students by `IsDefault` descending, then by student ID.

## 非功能需求

- **性能**：单条关联/解除操作 P95 < 200ms；查询操作 P95 < 100ms。
- **安全**：关联操作仅管理员可执行；学生只能查询自己的关联用户；用户只能查询自己关联的学生。
- **可靠性**：关联与解除操作通过 `IUnitOfWork.SaveChangesAsync` 事务保护，避免部分写入。
- **数据完整性**：`(student_id, user_id)` 唯一约束保证同一关联只存在一次；`student_id` 外键关联学生档案表，级联删除。

## 测试策略

- **覆盖率目标**：`StudentUserMappingDomainService` 代码行覆盖率 ≥ 80%，分支覆盖率 ≥ 75%。
- **必须测试的错误路径**：学生不存在时关联、关联已存在时幂等、解除不存在的关联、解除最后一个关联、设置默认时关联不存在。
- **测试环境要求**：使用 `xUnit + Moq` 进行单元测试；所有外部依赖（仓储、工作单元）均可替换。
- **禁止事项**：不得在测试中访问真实数据库；不得依赖时间戳做精确相等断言。
