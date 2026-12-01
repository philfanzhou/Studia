# IdentityAccountBinding

## 功能名称和一句话概括

IdentityAccountBinding — `ruoyu.student` 提供 Identity 账户与学生的绑定和解绑能力，确保每个学生至少保留一个关联账户。

## 所属功能块

- 功能块：`Integration / Identity`
- 方向：`逻辑依赖（student 不主动调用 Identity API）`

## 核心用户故事

1. **绑定账户到学生**：作为管理员，我需要将 Identity 账户绑定到特定学生，建立账户与学生的操作关系。
2. **解绑账户**：作为管理员，我需要解除 Identity 账户与学生的绑定，但必须保证学生至少保留一个关联账户。

## 关键验收条件摘要

- AC-1：通过 `LinkIdentityAccountToStudent` 可绑定新账户到学生
- AC-2：通过 `UnlinkIdentityAccountFromStudent` 可解绑账户，但最后一个账户不可解绑
- AC-3：重复绑定同一账户到同一学生应幂等返回成功
- AC-4：所有 identity_account_id 参数必须为合法 GUID 格式，否则返回 `InvalidArgument`
- AC-5：student 不验证 Identity 账户是否真实存在

## 范围外

- 不实现用户登录和认证
- 不实现 Identity 账户的创建和管理
- 不实现 Identity 服务的 gRPC 调用
- 不实现学生上下文解析和默认学生设置（由 IdentityContextResolution 负责）

## 文档索引

- [02-SPEC.md](./02-SPEC.md)
- [03-DESIGN.md](./03-DESIGN.md)
- [04-TASKS.md](./04-TASKS.md)
- [05-TESTS.md](./05-TESTS.md)
- [06-CONVENTIONS.md](./06-CONVENTIONS.md)
