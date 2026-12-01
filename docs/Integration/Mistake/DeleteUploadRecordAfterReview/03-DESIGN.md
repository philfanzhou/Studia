# DeleteUploadRecordAfterReview — 设计说明

## 目录位置

```text
src/services/ruoyu.student/docs/Integration/Mistake/DeleteUploadRecordAfterReview/
├── 01-FEATURE.md
├── 02-SPEC.md
├── 03-DESIGN.md
├── 04-TASKS.md
├── 05-TESTS.md
└── 06-CONVENTIONS.md
```

## 交互双方

- 调用方：`ruoyu.mistake`
- 被调用方：`ruoyu.student`
- 典型触发者：审核完成后清理
- 协议：gRPC

## 推荐实现边界

- `ruoyu.mistake` 只持有 `recordId`、`studentId`
- `ruoyu.student` 负责定位上传记录并执行删除
- `StudentLearningGrpcServiceImpl.DeleteUploadRecordAfterReview` 负责参数校验和调用
- `ImageUploadDomainService.DeleteUploadRecordAfterReviewAsync` 负责业务逻辑

## 数据流

1. mistake 在审核完成后发起 `DeleteUploadRecordAfterReview`
2. student 校验 `recordId` 格式和 `studentId` 非空
3. student 通过 `GetByIdAndStudentIdAsync(id, studentId)` 校验归属
4. student 检查记录是否仍有图片
5. 若仍有图片，拒绝删除，返回 `success = false`
6. 若无图片，删除记录及关联指纹
7. student 返回 `success = true/false`

## 关键设计决策

- **不删除 OSS 文件**：mistake 服务在审核完成后已复制/处理了图片，student 侧无需再清理 OSS 文件。这与 `DeleteUploadRecordAsync`（会删除 OSS 文件）不同。
- **记录不存在视为成功**：若记录已被删除，说明目标状态已达到，返回 `success = true`。

## 错误处理

- 无效 recordId 格式：返回 `StatusCode.InvalidArgument`
- studentId 为空：返回 `StatusCode.InvalidArgument`
- 记录仍有图片：返回 `success = false`

## 边界决策

- mistake 不直接写 student 数据库
- student 不接管 mistake 的审核状态
- 该交互只处理"记录清理"，不处理 OSS 文件
