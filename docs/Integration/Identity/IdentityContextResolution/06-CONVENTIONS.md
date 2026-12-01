# IdentityContextResolution — 约定

## 命名约定

- 功能块名：`Identity`
- 功能点名：`IdentityContextResolution`
- 方向标注为 `逻辑依赖（student 不主动调用 Identity API）`

## 交互约定

- student 不验证 Identity 账户是否真实存在
- 查询和设置默认是 portal 上下文解析的一部分

## 日志约定

- 默认学生变更时记录操作者和学生 ID
- 不记录 Identity 账户的敏感信息
