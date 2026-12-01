# IdentityAccountBinding — 详细需求规格

## 功能概述

本功能点定义 `ruoyu.student` 如何处理 Identity 账户与学生的绑定和解绑。

## 功能要求

- FR-01：通过 `LinkIdentityAccountToStudent` 绑定新账户到学生
- FR-02：通过 `UnlinkIdentityAccountFromStudent` 解绑账户，但最后一个账户不可解绑
- FR-03：重复绑定同一账户到同一学生应幂等返回成功
- FR-04：identity_account_id 必须为合法 GUID 格式

## 验收标准

- AC-FR-01：绑定成功后学生关联列表包含新账户
- AC-FR-02：解绑最后一个账户时返回 `success = false`
- AC-FR-03：重复绑定幂等返回成功
- AC-FR-04：无效 GUID 格式返回 `InvalidArgument`

## 非功能要求

- 安全：绑定/解绑操作应有审计日志
- 兼容性：新增字段追加，不破坏既有字段号
