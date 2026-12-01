# RemoveImagesFromRecord

## 功能名称和一句话概括

RemoveImagesFromRecord — `ruoyu.mistake` 在审核或清理完成后，回调 `ruoyu.student` 移除上传记录中的已消费图片引用，并在需要时删除空记录。

## 所属功能块

- 功能块：`Integration / Mistake`
- 方向：`mistake -> student`

## 核心用户故事

1. **审核完成后回清上传容器**：作为 Mistake 服务，当错题审核已经消费完上传图片后，我希望通知 student 把这些图片从上传记录里移除，避免上传记录长期残留无用图片。
2. **最后一张图片被移除时自动删记录**：作为系统，我希望当一条上传记录的最后一张图片也被清理后，student 自动删除整条记录和关联指纹，而不是留下空壳记录。

## 关键验收条件摘要

- AC-1：mistake 通过 `StudentLearningGrpcService.RemoveImagesFromRecord` 调用 student
- AC-2：请求必须包含 `record_id`、`student_id`、`image_paths`
- AC-3：student 移除成功后返回剩余图片数和是否整条记录被删除
- AC-4：student 负责清理 `image_fingerprint` 与 OSS 文件
- AC-5：调用失败时，mistake 记录错误但不应回滚整体审核完成结果

## 范围外

- 不实现 mistake 的审核状态流转
- 不实现 teacher/admin portal 页面逻辑
- 不实现跨库分布式事务
- 不在 mistake 中直接修改 student 数据库

## 文档索引

- [02-SPEC.md](./02-SPEC.md)
- [03-DESIGN.md](./03-DESIGN.md)
- [04-TASKS.md](./04-TASKS.md)
- [05-TESTS.md](./05-TESTS.md)
- [06-CONVENTIONS.md](./06-CONVENTIONS.md)
