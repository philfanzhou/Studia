# Identity

本功能块描述 `ruoyu.student` 与 `SignaCore` 之间的逻辑集成边界。

当前功能点：

- [IdentityContextResolution](./IdentityContextResolution/01-FEATURE.md)
- [IdentityAccountBinding](./IdentityAccountBinding/01-FEATURE.md)

边界说明：

- `student <-> Identity`：逻辑依赖，student 不主动调用 Identity API，而是通过 `identity_account_id` 建立关联
- student 只持有账户 ID 引用，不拥有认证数据
- 账户真实性由上游 portal 或 Identity 服务本身保证
