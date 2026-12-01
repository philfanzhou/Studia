# IdentityAccountBinding — 任务拆解

## 开发任务

- [x] 核对 `LinkIdentityAccountToStudent` 的幂等性实现
- [x] 核对 `UnlinkIdentityAccountFromStudent` 的最少账户保护逻辑

## 文档任务

- [x] 保持本功能点与 UserStudentLink 模块文档的描述一致

## 验证任务

- [ ] 验证绑定和解绑操作
- [ ] 验证解绑最后一个账户被拒绝
- [ ] 验证重复绑定幂等返回成功
