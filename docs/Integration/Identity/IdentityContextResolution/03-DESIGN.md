# IdentityContextResolution — 设计说明

## 交互双方

- 调用方：各 portal（user_portal / teacher_portal）
- 被调用方：`ruoyu.student`（StudentManagementGrpcService）
- 协议：gRPC
- 前置依赖：用户已通过 Identity 认证

## 推荐实现边界

- portal 负责用户认证
- student 不验证 Identity 账户是否真实存在
- student 只提供学生域数据

## 数据流

1. 用户在 portal 登录
2. portal 调用 `GetStudentsByIdentityAccountId` 获取关联学生列表
3. 若有多个学生，portal 展示切换选项
4. portal 调用 `SetDefaultStudent` 设置默认学生

## 错误处理

- identity_account_id 格式无效：返回 `InvalidArgument`
- 账户无关联学生：返回空列表（非错误）

## 边界决策

- student 不验证 Identity 账户是否真实存在
- 查询和设置默认是同一 portal 上下文链路的两个步骤
