# RemoveImagesFromRecord — 约定

## 命名约定

- 功能块名：`Mistake`
- 功能点名：`RemoveImagesFromRecord`
- 方向始终标注为 `mistake -> student`

## 交互约定

- 必须同时携带 `recordId` 和 `studentId`
- 只通过 gRPC 契约交互，不跨服务直连数据库
- 响应必须体现 `recordDeleted` 和 `remainingImageCount`

## 日志约定

- 记录调用来源、记录 ID、学生 ID、待移除路径数量
- 不直接打印完整 OSS 路径列表，避免日志过长和泄露
