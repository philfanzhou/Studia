# StudentQuery — 详细需求规格 (SPEC)

## 功能概述和用户故事

**概述**：学生档案查询提供两种查询模式——单条查询和分页列表查询。单条查询通过 ID 获取完整档案（含关联用户列表），列表查询支持按姓名和年级筛选并分页返回。

**用户故事 1（管理员查询详情）**：作为管理员，我要通过学生 ID 查询其完整档案，系统返回姓名、年级、关联用户列表、创建时间等信息；若学生不存在则返回 NotFound 错误。

**用户故事 2（管理员浏览列表）**：作为管理员，我要按年级筛选学生列表并分页浏览，系统按创建时间倒序返回结果，每页最多 100 条，让我能高效地浏览和管理学生数据。

## 功能要求清单（可独立测试）

- [x] FR-01 能通过 ID 查询单个学生档案，返回包含关联用户 ID 列表的完整信息。
- [x] FR-02 学生不存在时 gRPC 返回 `RpcException(StatusCode.NotFound)`。
- [x] FR-03 能按姓名模糊搜索和按年级精确筛选查询学生列表。
- [x] FR-04 列表查询结果按创建时间倒序排列。
- [x] FR-05 分页参数 `page` 最小为 1（≤0 自动修正为 1），`pageSize` 范围 1-100（默认 20，超出自动修正）。
- [x] FR-06 列表查询返回分页元数据：`total_count`、`page`、`page_size`。
- [x] FR-07 gRPC 层校验学生 ID 必须为合法 GUID 格式。

## 详细的验收标准（可自动验证）

- AC-FR-01：调用 `GetByIdAsync(id)` 后，返回的 `StudentProfileModel.UserIds` 包含该学生关联的所有用户 ID。
- AC-FR-02：对不存在的 ID 调用 `GetByIdAsync` 返回 `null`；gRPC 层抛出 `RpcException(StatusCode.NotFound, "Student not found")`。
- AC-FR-03：调用 `ListAsync(nameFilter: "张", gradeFilter: Grade.Middle1, page: 1, pageSize: 10)` 时，结果仅包含姓名含"张"且年级为 `Middle1` 的学生。
- AC-FR-04：列表查询结果的 `Items` 按 `CreatedAt` 降序排列。
- AC-FR-05：`page = 0` 被修正为 1；`pageSize = 0` 被修正为 20；`pageSize = 200` 被修正为 100。
- AC-FR-06：`PagedStudentResponse.TotalCount` 与数据库中符合条件的记录总数一致。
- AC-FR-07：gRPC 传入非法 GUID 格式的学生 ID 时，应抛出 `RpcException(StatusCode.InvalidArgument)`。

## 非功能需求

- **性能**：单条查询 P95 < 100ms；分页查询（每页 50 条）P95 < 150ms。
- **安全**：学生只能查询自己的档案（由上层 API 网关负责鉴权）；管理员可查询任意学生档案。
- **可靠性**：查询操作为只读，不涉及事务。
- **可观测性**：关键错误（数据库查询失败）应通过 `ILogger` 记录 Error 级别日志。

## 测试策略

- **覆盖率目标**：`StudentProfileDomainService.GetByIdAsync` 和 `ListAsync` 代码行覆盖率 ≥ 80%。
- **必须测试的错误路径**：学生不存在、非法 GUID 格式、分页参数边界。
- **测试环境要求**：使用 `xUnit + Moq` 进行单元测试；所有外部依赖（仓储）均可替换。
- **禁止事项**：不得写入真实生产数据库；不得依赖时间戳做精确相等断言。
