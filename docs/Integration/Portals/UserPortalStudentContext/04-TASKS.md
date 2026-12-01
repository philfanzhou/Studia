# UserPortalStudentContext — 任务拆解

## 开发任务

- [x] 确认 portal 登录后是否统一调用 `GetStudentsByIdentityAccountId`（portal 侧职责，student 侧已提供 GetStudentsByIdentityAccountId RPC）
- [x] 确认 `SetDefaultStudent` 的调用时机（portal 侧职责，student 侧已提供 SetDefaultStudent RPC）
- [x] 核对 `StudentDto` 字段与 portal 展示需求的一致性（已确认：StudentDto 含 id, name, grade, identity_account_ids, created_at, updated_at, is_default）
- [x] 核对开放学科查询的 `active_only` 参数使用（已确认：GetStudentOpenSubjects RPC 支持 active_only 参数，分别调用 GetActiveSubjectsAsync/GetAllSubjectsAsync）

## 文档任务

- [ ] 保持本功能点与 `SystemContext.md` 的 portal 定位一致
- [ ] 保持本功能点与 `KeyFlows.md` 的登录解析时序一致

## 验证任务

- [ ] 验证登录后获取学生列表
- [ ] 验证设置默认学生
- [ ] 验证无效 account_id 返回错误
