# UserPortalStudentContext — 设计说明

## 目录位置

```text
src/services/ruoyu.student/docs/Integration/Portals/UserPortalStudentContext/
├── 01-FEATURE.md
├── 02-SPEC.md
├── 03-DESIGN.md
├── 04-TASKS.md
├── 05-TESTS.md
└── 06-CONVENTIONS.md
```

## 交互双方

- 调用方：`user_portal`
- 被调用方：`ruoyu.student`
- 协议：gRPC（StudentManagementGrpcService）
- 前置依赖：Identity 认证完成

## 推荐实现边界

- `user_portal` 负责登录流程和会话管理
- `user_portal` 从 Identity 获取 account_id 后调用 student
- `ruoyu.student` 只提供学生域数据，不处理认证

## 数据流

1. 用户在 user_portal 登录
2. portal 通过 Identity 验证获取 `identity_account_id`
3. portal 调用 `GetStudentsByIdentityAccountId(account_id)`
4. student 查询 `student_user_mapping` 表返回关联学生列表
5. portal 展示可切换学生上下文
6. 用户选择默认学生时，portal 调用 `SetDefaultStudent`

## 错误处理

- 无效 account_id 格式：返回 `InvalidArgument`
- 账户无关联学生：返回空列表（不是错误）
- student 服务不可用：portal 应有降级策略

## 边界决策

- student 不负责登录态验证
- student 不持有用户名、密码等认证数据
- portal 不应缓存学生列表作为真相源
