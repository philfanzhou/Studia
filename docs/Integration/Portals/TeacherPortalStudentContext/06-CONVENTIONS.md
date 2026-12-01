# TeacherPortalStudentContext — 约定

## 命名约定

- 功能块名：`Portals`
- 功能点名：`TeacherPortalStudentContext`
- 方向始终标注为 `teacher_portal -> student`

## 交互约定

- portal 先完成登录认证，再调 student
- student 不验证教师权限，只根据 account_id 返回数据
- 教师可查看的学生范围由 portal 控制

## 日志约定

- 记录 teacher account_id 和查询的 student_id
- 不记录学生敏感信息
- 可通过 account_id 串联 portal 和 student 日志
