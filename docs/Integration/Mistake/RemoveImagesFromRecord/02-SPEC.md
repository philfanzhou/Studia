# RemoveImagesFromRecord — 详细需求规格

## 功能概述

本功能点定义 `ruoyu.mistake` 如何在审核完成后调用 `ruoyu.student` 清理上传记录中的已消费图片，保持学生上传容器与错题侧消费结果一致。

## 功能要求

- FR-01：mistake 必须通过 gRPC 调用 student 的 `RemoveImagesFromRecord`
- FR-02：请求必须包含 `recordId`、`studentId`、`imagePaths`
- FR-03：student 必须只在对应 `recordId + studentId` 的记录内移除图片，防止越权清理
- FR-04：移除后若记录无剩余图片，student 必须删除整条记录
- FR-05：移除图片时，student 必须同步清理指纹和 OSS 文件引用
- FR-06：重复调用相同图片路径时，结果应表现为幂等，不因目标已不存在而破坏其他数据
- FR-07：记录状态为 Processing 时，student 必须拒绝移除操作，返回失败
- FR-08：调用失败时，mistake 记录错误并允许后续补偿，不要求和审核完成形成分布式事务

## 验收标准

- AC-FR-01：mistake 调用后，student 返回 `recordDeleted` 和 `remainingImageCount`
- AC-FR-02：部分图片被移除时，上传记录仍保留且剩余图片正确
- AC-FR-03：最后一张图片被移除时，上传记录和关联指纹被删除
- AC-FR-04：错误的 `studentId` 或 `recordId` 不会误删其他学生数据
- AC-FR-05：重复移除同一批图片路径时，调用结果不会引入异常性的重复删除
- AC-FR-07：记录处于 Processing 状态时，移除请求被拒绝并返回 `Success = false`

## 非功能要求

- 安全：日志中不输出完整敏感图片内容，仅输出记录 ID、学生 ID、路径数量
- 可靠性：OSS 删除失败时需要具备补偿思路，不能让数据库状态无限悬空
- 可观测性：要能从日志定位是 mistake 发起的回清，还是 student 内部手工清理
- 兼容性：RPC 响应语义稳定，portal 和 mistake 侧都能明确处理结果
