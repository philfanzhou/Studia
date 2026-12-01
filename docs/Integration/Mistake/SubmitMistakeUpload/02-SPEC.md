# SubmitMistakeUpload — 详细需求规格

## 功能概述

本功能点定义 `ruoyu.student` 如何把上传分析得到的图片分组提交给 `ruoyu.mistake`。这是学生域到错题域的核心交接点。

## 功能要求

- FR-01：student 必须通过 gRPC 客户端调用 mistake 的 `SubmitMistakeUpload`
- FR-02：每次调用至少包含 `studentId`、`subject`、`grade`、`imagePaths`、`sourceUploadId`
- FR-03：`comments` 允许为空，但传输时必须转换为空字符串或明确的可空契约
- FR-04：同一条上传记录中的不同分组要独立提交
- FR-05：单个分组调用失败时，不得阻断其他分组提交
- FR-06：同一 `sourceUploadId` 重复提交时，应依赖 mistake 侧幂等保证不重复建条目
- FR-07：调用超时、网络错误、服务不可用等异常需要向 Worker 暴露，便于后续重试或人工介入

## 验收标准

- AC-FR-01：调用方可以从 `ruoyu.student` 内部统一入口发起提交，不直接散落在多个位置拼 gRPC 请求
- AC-FR-02：请求中的 `imagePaths` 数组与分析分组结果保持一致，顺序不被打乱
- AC-FR-03：Mistake 返回成功时，student 能拿到 `created_item_ids`
- AC-FR-04：Mistake 返回失败或抛异常时，当前分组被记录为失败，其他分组继续处理
- AC-FR-05：对同一 `sourceUploadId` 重复调用后，不产生重复错题数据

## 非功能要求

- 性能：单次 gRPC 提交应控制在合理超时窗口内，避免 Worker 长时间挂起
- 可观测性：日志应包含 `sourceUploadId`、`studentId`、分组图片数，不记录敏感原图内容
- 兼容性：新增字段优先追加，不得破坏既有 proto 字段号
- 可靠性：不要求分布式事务，但必须支持失败后重试
