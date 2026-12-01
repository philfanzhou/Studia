# IdentityContextResolution — 详细需求规格

## 功能概述

本功能点定义 portal 如何通过 `ruoyu.student` 解析用户的学生上下文和设置默认学生。

## 功能要求

- FR-01：通过 `GetStudentsByIdentityAccountId` 查询账户关联的所有学生
- FR-02：通过 `SetDefaultStudent` 设置默认学生
- FR-03：设置默认学生时自动清除旧默认，保证唯一性
- FR-04：identity_account_id 必须为合法 GUID 格式

## 验收标准

- AC-FR-01：查询返回包含是否默认标记的学生列表
- AC-FR-02：设置默认后旧默认被自动清除
- AC-FR-03：无效 GUID 格式返回 `InvalidArgument`

## 非功能要求

- 性能：查询应在 50ms 内返回
- 可观测性：默认学生变更应有日志
