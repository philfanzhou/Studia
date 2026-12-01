# OpenSubjectQuery — 详细需求规格 (SPEC)

## 功能概述和用户故事

**概述**：开放科目查询是学生端与管理端查看学生科目授权的核心只读能力，支持全量查询与仅查询生效中科目两种模式，基于 PostgreSQL 持久化与日期范围过滤。

**用户故事 1（学生查看）**：作为学生，我要查看自己当前被授权的开放科目，系统仅返回当前日期在开放时间范围内的科目，让我知道可以做哪些科目的作业。

**用户故事 2（管理员查看）**：作为管理员，我要查看指定学生的所有开放科目配置（含已过期的），以便确认科目授权是否正确或需要调整。

## 功能要求清单（可独立测试）

- [x] FR-01 能根据 `student_id` 查询该学生的所有开放科目记录，按 `subject` 升序排列。
- [x] FR-02 能根据 `student_id` + `active_only=true` 仅查询当前日期在 `open_start_date` 至 `open_end_date` 范围内的科目；`open_end_date` 为 NULL 视为永久有效。
- [x] FR-03 能对无效的 `student_id` 格式返回 gRPC `INVALID_ARGUMENT` 错误。
- [x] FR-04 返回的每条记录包含 `id`（字符串）、`subject`（int）、`open_start_date`（yyyy-MM-dd）、`open_end_date`（yyyy-MM-dd，NULL 时返回空字符串）、`is_active`（bool）。
- [x] FR-05 当学生无任何开放科目时返回空列表，不报错。

## 详细的验收标准（可自动验证）

- AC-FR-01：调用 `GetStudentOpenSubjects(studentId, active_only=false)` 后，返回该学生所有开放科目，`Subjects` 按 `subject` 升序排列，每条记录字段完整。
- AC-FR-02：调用 `GetStudentOpenSubjects(studentId, active_only=true)` 后，仅返回满足 `currentDate >= open_start_date AND (open_end_date IS NULL OR currentDate <= open_end_date)` 的记录。
- AC-FR-03：传入非 GUID 格式的 `student_id` 时，gRPC 返回 `StatusCode.InvalidArgument`。
- AC-FR-04：返回的 `open_start_date` 和 `open_end_date` 格式为 `yyyy-MM-dd`；`open_end_date` 为 NULL 时返回空字符串；`is_active` 由 `IsActiveOn(currentDate)` 计算。
- AC-FR-05：学生无开放科目时，`Subjects` 列表为空，`Success` 为隐式成功（无错误）。

## 非功能需求

- **性能**：查询操作 P95 < 100ms；使用 `(student_id, subject)` 唯一索引与 `(student_id, open_start_date, open_end_date)` 复合索引。
- **安全**：学生只能查询自己的开放科目（由上层鉴权保障）；管理员可查询任意学生。
- **可靠性**：只读操作，无事务风险。

## 测试策略

- **覆盖率目标**：`StudentOpenSubjectDomainService.GetActiveSubjectsAsync` 与 `GetAllSubjectsAsync` 代码行覆盖率 ≥ 80%。
- **必须测试的错误路径**：无效 `student_id` 格式、空结果、日期边界（当天恰好等于 start/end）、`open_end_date` 为 NULL。
- **测试环境要求**：使用 `xUnit + Moq` 进行单元测试；仓储接口可被 Moq 替换。
- **禁止事项**：不得在测试中访问真实数据库；不得依赖时间戳做精确相等断言。
