# OpenSubjectSet — 详细需求规格 (SPEC)

## 功能概述和用户故事

**概述**：开放科目设置是管理员为学生配置科目授权的核心写入能力，采用"先删后插"的 UPSERT 策略保证 `student_id + subject` 唯一约束，支持全量替换与清空操作。

**用户故事 1（管理员授权）**：作为管理员，我要为指定学生设置开放科目列表（含开放时间范围），系统自动替换原有配置，让我无需手动逐条处理冲突。

**用户故事 2（管理员清空）**：作为管理员，我要清空学生的所有开放科目，传入空列表即可完成，让我能快速重置学生配置。

## 功能要求清单（可独立测试）

- [x] FR-01 能接收 `student_id` 和科目列表，批量设置学生的开放科目。
- [x] FR-02 使用 UPSERT 策略：先删除该学生原有记录，再批量插入新记录，保证 `student_id + subject` 唯一。
- [x] FR-03 当科目列表为空时，清空该学生所有开放科目。
- [x] FR-04 校验科目编号范围 1–9（当前硬编码为 `item.Subject < 1 || item.Subject > 9`），超出范围返回 `INVALID_ARGUMENT`。
- [x] FR-05 校验日期格式：`open_start_date` 必须为合法日期；`open_end_date` 为空或合法日期。
- [x] FR-06 校验 `open_end_date` 不能早于 `open_start_date`。
- [x] FR-07 校验 `student_id` 格式，无效时返回 `INVALID_ARGUMENT`。
- [x] FR-08 设置成功后返回 `BoolResponse { Success = true }`。
- [x] FR-09 每条科目记录自动生成 `id`（Guid）、`created_at`、`updated_at`。

## 详细的验收标准（可自动验证）

- AC-FR-01：调用 `SetStudentOpenSubjects(studentId, subjects)` 后，数据库中该学生的开放科目与入参一致，旧记录全部被替换。
- AC-FR-02：设置前后查询该学生的科目列表，结果与最新设置一致，无残留旧记录。
- AC-FR-03：传入空 `subjects` 列表后，该学生无任何开放科目记录。
- AC-FR-04：传入 `subject = 0` 或 `subject = 10` 时，gRPC 返回 `StatusCode.InvalidArgument`。
- AC-FR-05：传入非法日期字符串（如 `"not-a-date"`）时，gRPC 返回 `StatusCode.InvalidArgument`。
- AC-FR-06：传入 `open_end_date < open_start_date` 时，gRPC 返回 `StatusCode.InvalidArgument`。
- AC-FR-07：传入非 GUID 格式的 `student_id` 时，gRPC 返回 `StatusCode.InvalidArgument`。
- AC-FR-08：成功设置后返回 `BoolResponse { Success = true, ErrorMessage = "" }`。
- AC-FR-09：新插入的记录 `Id != Guid.Empty`，`CreatedAt` 和 `UpdatedAt` 接近当前时间。

## 非功能需求

- **性能**：批量设置操作 P95 < 200ms。
- **安全**：仅管理员可设置学生的开放科目（由上层鉴权保障）。
- **数据完整性**：`student_id + subject` 唯一约束；UPSERT 操作在事务中完成。
- **可靠性**：先删后插在同一 `SaveChangesAsync` 中提交，保证原子性。

## 测试策略

- **覆盖率目标**：`StudentOpenSubjectDomainService.SetStudentSubjectsAsync` 与 `ClearStudentSubjectsAsync` 代码行覆盖率 ≥ 80%。
- **必须测试的错误路径**：无效 `student_id`、科目编号越界、非法日期、结束日期早于开始日期、空列表清空。
- **测试环境要求**：使用 `xUnit + Moq` 进行单元测试；仓储接口可被 Moq 替换。
- **禁止事项**：不得在测试中访问真实数据库；不得依赖时间戳做精确相等断言。
