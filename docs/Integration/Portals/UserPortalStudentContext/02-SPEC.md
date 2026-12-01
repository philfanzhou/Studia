# UserPortalStudentContext — 详细需求规格

## 功能概述

本功能点定义 `user_portal` 如何在用户登录后通过 `ruoyu.student` 获取学生上下文。portal 负责登录和会话，student 负责学生域数据。

## 功能要求

- FR-01：portal 必须在用户登录后，使用 Identity 账户 ID 调用 `GetStudentsByIdentityAccountId`
- FR-02：返回结果必须包含完整的 `StudentDto` 列表（id, name, grade, is_default 等）
- FR-03：portal 可调用 `SetDefaultStudent` 指定默认学生
- FR-04：portal 可调用 `GetStudentOpenSubjects` 查询学生的开放学科
- FR-05：portal 可调用 `GetAvailableSubjects` 获取系统支持的学科列表
- FR-06：student 不验证登录态，只根据 account_id 返回关联数据
- FR-07：无效的 account_id 格式应返回 `InvalidArgument` 错误

## 验收标准

- AC-FR-01：登录后 portal 能获取到与当前账户关联的学生列表
- AC-FR-02：列表中至少一个学生标记为 `is_default = true`
- AC-FR-03：设置默认学生后，后续查询中该学生的 `is_default` 为 true
- AC-FR-04：开放学科列表只返回 `active_only = true` 的有效学科
- AC-FR-05：无效 account_id 格式返回明确的 gRPC 错误码

## 非功能要求

- 安全：student 不暴露用户密码和认证信息
- 性能：学生列表查询应在合理时间内返回
- 可观测性：日志应包含 account_id 和返回学生数量
- 兼容性：StudentDto 新增字段优先追加，不破坏既有字段号
