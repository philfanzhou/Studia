# TeacherPortalStudentContext

## 功能名称和一句话概括

TeacherPortalStudentContext — `teacher_portal` 在教师登录后，通过 `ruoyu.student` 获取教师可操作的学生上下文和学生详情。

## 所属功能块

- 功能块：`Integration / Portals`
- 方向：`teacher_portal -> student`

## 核心用户故事

1. **教师获取可操作学生**：作为教师，我在 teacher portal 登录后，希望看到与当前账户关联的学生列表，用于后续错题审核等操作。
2. **查看学生详情**：作为教师，我需要查看特定学生的档案信息和开放学科，以便了解学生学情。

## 关键验收条件摘要

- AC-1：teacher_portal 通过 gRPC 调用 student 的 `GetStudentsByIdentityAccountId`
- AC-2：教师可调用 `GetStudent` 获取特定学生的详细信息
- AC-3：教师可查询学生的开放学科列表
- AC-4：student 不负责教师权限验证，只提供学生域数据

## 范围外

- 不实现教师登录和认证流程
- 不实现教师权限管理
- 不实现 portal 页面展示逻辑
- 不实现错题审核业务逻辑

## 文档索引

- [02-SPEC.md](./02-SPEC.md)
- [03-DESIGN.md](./03-DESIGN.md)
- [04-TASKS.md](./04-TASKS.md)
- [05-TESTS.md](./05-TESTS.md)
- [06-CONVENTIONS.md](./06-CONVENTIONS.md)
