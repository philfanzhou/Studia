# DeleteUploadRecordAfterReview

## 功能名称和一句话概括

DeleteUploadRecordAfterReview — `ruoyu.mistake` 在审核完成后删除已无图片的上传记录，清理 student 侧残留数据。

## 所属功能块

- 功能块：`Integration / Mistake`
- 方向：`mistake -> student`

## 核心用户故事

1. **审核完成后清理空记录**：作为 Mistake 服务，当审核完成且所有图片已被消费/移除后，我需要通知 student 删除这条空的上传记录，避免数据库残留空壳记录。
2. **有图片时拒绝删除**：作为系统，我希望只有当上传记录确实没有剩余图片时才允许删除，防止误删仍在使用中的记录。

## 关键验收条件摘要

- AC-1：mistake 通过 `StudentLearningGrpcService.DeleteUploadRecordAfterReview` 调用 student
- AC-2：请求必须包含 `record_id`、`student_id`
- AC-3：记录不存在时返回 `success = true`（视为已达目标状态）
- AC-4：记录仍有图片时拒绝删除，返回 `success = false`
- AC-5：成功时删除记录及关联指纹，不删除 OSS 文件

## 范围外

- 不实现 mistake 的审核状态流转
- 不实现 OSS 文件清理（mistake 已复制/处理图片，student 无需再清理）
- 不实现 portal 页面交互

## 文档索引

- [02-SPEC.md](./02-SPEC.md)
- [03-DESIGN.md](./03-DESIGN.md)
- [04-TASKS.md](./04-TASKS.md)
- [05-TESTS.md](./05-TESTS.md)
- [06-CONVENTIONS.md](./06-CONVENTIONS.md)
