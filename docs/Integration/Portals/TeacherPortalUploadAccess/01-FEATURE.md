# TeacherPortalUploadAccess

## 功能名称和一句话概括

TeacherPortalUploadAccess — `teacher_portal` 在错题审核链路中，通过 `ruoyu.student` 读取学生上传记录、回看上传来源，并执行审核后的图片退回和记录清理操作。

## 所属功能块

- 功能块：`Integration / Portals`
- 方向：`teacher_portal -> student`

## 核心用户故事

1. **审核时回看上传来源**：作为教师，在审核错题时我需要查看学生的上传记录和原始图片，了解错题的来源上下文。
2. **退回不合格上传**：作为教师，我需要将不合格的上传记录标记为"已退回"，并附上退回原因。
3. **审核后清理记录**：作为教师，审核完成后我需要删除不再需要的上传记录。

## 关键验收条件摘要

- AC-1：teacher_portal 通过 gRPC 调用 student 的上传记录查询接口
- AC-2：教师可查看特定学生的上传记录列表和单条记录详情
- AC-3：教师可将上传记录标记为"已退回"（RETURNED 状态）
- AC-4：教师可在审核后删除上传记录
- AC-5：所有操作必须携带 student_id，防止跨学生越权

## 范围外

- 不实现教师登录和认证流程
- 不实现错题审核业务逻辑（归 mistake 服务）
- 不实现 portal 页面展示逻辑
- 不实现图片上传功能

## 文档索引

- [02-SPEC.md](./02-SPEC.md)
- [03-DESIGN.md](./03-DESIGN.md)
- [04-TASKS.md](./04-TASKS.md)
- [05-TESTS.md](./05-TESTS.md)
- [06-CONVENTIONS.md](./06-CONVENTIONS.md)
