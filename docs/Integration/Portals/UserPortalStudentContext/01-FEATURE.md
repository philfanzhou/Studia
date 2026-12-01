# UserPortalStudentContext

## 功能名称和一句话概括

UserPortalStudentContext — `user_portal` 在用户登录后，通过 `ruoyu.student` 解析当前 Identity 账户可操作的学生列表和默认学生上下文。

## 所属功能块

- 功能块：`Integration / Portals`
- 方向：`user_portal -> student`

## 核心用户故事

1. **登录后获取可切换学生**：作为学生家长，我在 user portal 登录后，希望看到与当前账户关联的所有学生，并能切换当前操作的学生上下文。
2. **设置默认学生**：作为学生家长，我希望设置一个默认学生，下次登录时自动选中该学生。

## 关键验收条件摘要

- AC-1：user_portal 通过 gRPC 调用 student 的 `GetStudentsByIdentityAccountId`
- AC-2：返回的学生列表包含学生 ID、姓名、年级、是否默认等信息
- AC-3：portal 可调用 `SetDefaultStudent` 设置默认学生
- AC-4：portal 可查询学生的开放学科列表
- AC-5：student 不负责登录认证，只提供学生域数据

## 范围外

- 不实现用户登录和认证流程
- 不实现 Identity 账户管理
- 不实现 portal 页面展示逻辑
- 不实现学生档案的增删改

## 文档索引

- [02-SPEC.md](./02-SPEC.md)
- [03-DESIGN.md](./03-DESIGN.md)
- [04-TASKS.md](./04-TASKS.md)
- [05-TESTS.md](./05-TESTS.md)
- [06-CONVENTIONS.md](./06-CONVENTIONS.md)
