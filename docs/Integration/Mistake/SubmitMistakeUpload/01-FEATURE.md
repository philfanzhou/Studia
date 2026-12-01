# SubmitMistakeUpload

## 功能名称和一句话概括

SubmitMistakeUpload — `ruoyu.student` 在上传分析完成后，把图片分组结果提交给 `ruoyu.mistake` 创建错题条目。

## 所属功能块

- 功能块：`Integration / Mistake`
- 方向：`student -> mistake`

## 核心用户故事

1. **分析完成自动建错题**：作为上传分析链路，当一组图片已经被判定为同一道题时，我希望自动调用 Mistake 服务创建错题条目，而不是停留在 student 内部。
2. **重复提交不产生重复错题**：作为系统运维人员，我希望同一个 `source_upload_id` 重复提交时仍然幂等，不会生成重复的 `mistake_item`。

## 关键验收条件摘要

- AC-1：student 通过 gRPC 调用 mistake 的 `SubmitMistakeUpload`
- AC-2：请求必须携带 `studentId`、`subject`、`grade`、`imagePaths`、`comments`、`sourceUploadId`
- AC-3：调用失败时异常向上传播到 Worker，由 Worker 决定后续处理
- AC-4：同一 `sourceUploadId` 重复调用不应重复创建错题
- AC-5：每个图片分组独立提交，一个分组失败不影响其他分组

## 范围外

- 不实现 Mistake 服务端创建错题的业务逻辑
- 不实现审核、删除、查询错题
- 不实现 portal 页面交互
- 不实现跨服务统一事务

## 文档索引

- [02-SPEC.md](./02-SPEC.md)
- [03-DESIGN.md](./03-DESIGN.md)
- [04-TASKS.md](./04-TASKS.md)
- [05-TESTS.md](./05-TESTS.md)
- [06-CONVENTIONS.md](./06-CONVENTIONS.md)
