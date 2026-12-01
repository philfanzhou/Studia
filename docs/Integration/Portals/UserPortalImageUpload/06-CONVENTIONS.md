# UserPortalImageUpload — 约定

## 命名约定

- 功能块名：`Portals`
- 功能点名：`UserPortalImageUpload`
- 方向始终标注为 `user_portal -> student`

## 交互约定

- portal 先写 staging，再调 student
- student 主责上传记录、指纹、状态与分析入队
- portal 不本地持久化上传真相

## 日志约定

- portal 与 student 都应记录可串联的请求标识或记录 ID
- 不在日志中长期暴露可访问图片地址
