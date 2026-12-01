# TeacherPortalUploadAccess — 任务拆解

## 开发任务

- [x] 确认 teacher_portal 审核页面调用了哪些 student 接口
- [x] 核对 `DeleteUploadRecordAfterReview` 的权限校验
- [x] 核对查询接口的 student_id 校验

## 文档任务

- [x] 保持本功能点与 `SystemContext.md` 的 teacher_portal 定位一致
- [x] 保持本功能点与 `KeyFlows.md` 的审核回清时序一致

## 验证任务

- [ ] 验证查询学生上传记录
- [ ] 验证退回操作
- [ ] 验证审核后删除
- [ ] 验证跨学生越权被拒绝
