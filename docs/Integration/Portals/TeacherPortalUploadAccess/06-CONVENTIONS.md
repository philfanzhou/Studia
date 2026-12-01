# TeacherPortalUploadAccess — 约定

## 命名约定

- 功能块名：`Portals`
- 功能点名：`TeacherPortalUploadAccess`
- 方向始终标注为 `teacher_portal -> student`

## 交互约定

- 所有操作必须携带 student_id
- student 校验记录归属，防止跨学生越权
- 退回操作只更新状态，不触发其他服务调用

## 日志约定

- 记录 teacher account_id、student_id 和 record_id
- 退回操作记录退回原因
- 删除操作记录操作结果
