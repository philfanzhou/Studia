# IdentityContextResolution — 任务拆解

## 开发任务

- [x] 核对 `GetStudentsByIdentityAccountId` 的返回字段（已确认：返回 StudentListResponse，含 StudentDto：id, name, grade, identity_account_ids, created_at, updated_at, is_default）
- [x] 核对 `SetDefaultStudent` 的唯一性保证（已确认：SetDefaultStudentAsync 先调 ClearDefaultByUserIdAsync 清除旧默认，再调 SetDefaultAsync 设置新默认，在同一 SaveChangesAsync 中提交）

## 文档任务

- [ ] 保持本功能点与 UserPortalStudentContext / TeacherPortalStudentContext 的描述一致

## 验证任务

- [ ] 验证查询返回包含是否默认标记
- [ ] 验证设置默认后旧默认被清除
