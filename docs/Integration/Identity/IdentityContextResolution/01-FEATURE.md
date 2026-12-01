# IdentityContextResolution

## 功能名称和一句话概括

IdentityContextResolution — `ruoyu.student` 通过 `identity_account_id` 解析用户可操作的学生上下文，并提供默认学生设置能力。

## 所属功能块

- 功能块：`Integration / Identity`
- 方向：`逻辑依赖（student 不主动调用 Identity API）`

## 核心用户故事

1. **登录后解析学生上下文**：作为 portal，用户登录后我需要通过 Identity 账户 ID 查询关联的学生列表，以确定用户可操作的学生上下文。
2. **设置默认学生**：作为 portal，我需要为多学生账户设置默认学生，简化用户操作。

## 关键验收条件摘要

- AC-1：通过 `GetStudentsByIdentityAccountId` 可查询账户关联的所有学生
- AC-2：返回的学生列表包含学生 ID、姓名、年级、是否默认等信息
- AC-3：通过 `SetDefaultStudent` 可设置默认学生
- AC-4：同一用户下只能有一个默认学生，设置新默认时自动清除旧默认
- AC-5：所有 identity_account_id 参数必须为合法 GUID 格式，否则返回 `InvalidArgument`
- AC-6：student 不验证 Identity 账户是否真实存在

## 范围外

- 不实现用户登录和认证
- 不实现 Identity 账户的创建和管理
- 不实现 Identity 服务的 gRPC 调用
- 不实现账户绑定/解绑（由 IdentityAccountBinding 负责）

## 文档索引

- [02-SPEC.md](./02-SPEC.md)
- [03-DESIGN.md](./03-DESIGN.md)
- [04-TASKS.md](./04-TASKS.md)
- [05-TESTS.md](./05-TESTS.md)
- [06-CONVENTIONS.md](./06-CONVENTIONS.md)
