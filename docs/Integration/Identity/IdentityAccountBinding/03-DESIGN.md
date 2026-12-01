# IdentityAccountBinding — 设计说明

## 交互双方

- 调用方：User Portal 管理端（`ConsoleStudentsController`，[ADR-0030](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0030-portal-hosted-administration.md)），以及停用前的 `Ruoyu.Admin`（IdentityAccountsController）
- 被调用方：`ruoyu.student`（`StudentHttpEndpoints`：`/api/students/{id}/accounts*`）
- 协议：HTTP（原 gRPC 已 1:1 迁移为 HTTP）
- 前置依赖：管理员已通过 Identity 认证

## 推荐实现边界

- 调用方负责管理员认证和权限控制（User Portal 管理端要求 SignaCore 管理员会话）
- student 不验证 Identity 账户是否真实存在
- 绑定/解绑是正反操作，放在同一 feature 中

## 数据流

1. 管理员绑定账户：portal 调用 `LinkIdentityAccountToStudent`
2. student 校验参数、创建映射记录
3. 管理员解绑账户：portal 调用 `UnlinkIdentityAccountFromStudent`
4. student 校验是否为最后一个关联，若是则拒绝

## 错误处理

- identity_account_id 格式无效：返回 `InvalidArgument`
- 学生不存在：返回 `NotFound`
- 解绑最后一个账户：返回 `success = false`

## 边界决策

- student 不验证 Identity 账户是否真实存在
- 绑定/解绑是正反操作，共享同一 Domain Service
