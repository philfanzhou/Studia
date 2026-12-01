# DeleteUploadRecordAfterReview — 详细需求规格

## 功能概述

本功能点定义 `ruoyu.mistake` 如何在审核完成后删除已无图片的上传记录。这是错题审核完成后的清理机制。

## 功能要求

- FR-01：mistake 必须通过 gRPC 调用 student 的 `DeleteUploadRecordAfterReview`
- FR-02：请求必须包含 `recordId`、`studentId`
- FR-03：student 必须通过 `GetByIdAndStudentIdAsync(id, studentId)` 校验归属关系
- FR-04：记录不存在时返回 `success = true`（视为已达目标状态）
- FR-05：记录仍有图片时拒绝删除，返回 `success = false`
- FR-06：成功时删除记录及关联指纹，不删除 OSS 文件（mistake 已复制/处理了图片）

## 验收标准

- AC-FR-01：无图片的记录被成功删除
- AC-FR-02：有图片的记录被拒绝删除
- AC-FR-03：不存在的记录返回 `success = true`
- AC-FR-04：OSS 文件不被删除

## 非功能要求

- 安全：校验 studentId 归属，防止越权
- 可观测性：日志应包含 recordId、studentId、剩余图片数
- 兼容性：RPC 响应语义稳定
