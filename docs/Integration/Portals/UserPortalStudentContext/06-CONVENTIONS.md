# UserPortalStudentContext — 约定

## 命名约定

- 功能块名：`Portals`
- 功能点名：`UserPortalStudentContext`
- 方向始终标注为 `user_portal -> student`

## 交互约定

- portal 先完成登录认证，再调 student
- student 不验证登录态，只根据 account_id 返回数据
- portal 不本地持久化学生列表作为真相源

## 日志约定

- 记录 account_id 和返回学生数量
- 不记录学生敏感信息
- 可通过 account_id 串联 portal 和 student 日志
