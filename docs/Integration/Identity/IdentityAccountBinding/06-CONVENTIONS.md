# IdentityAccountBinding — 约定

## 命名约定

- 功能块名：`Identity`
- 功能点名：`IdentityAccountBinding`
- 方向标注为 `逻辑依赖（student 不主动调用 Identity API）`

## 交互约定

- student 不验证 Identity 账户是否真实存在
- 绑定/解绑是正反操作，放在同一 feature 中

## 日志约定

- 绑定/解绑操作记录操作者、学生 ID 和账户 ID
- 不记录 Identity 账户的敏感信息
