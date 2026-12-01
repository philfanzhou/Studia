# SubmitMistakeUpload — 任务拆解

## 开发任务

- [x] 确认 `IUploadDispatcher` 作为统一分发抽象存在（已重构，替代原 `IMistakeSubmitter`）
- [x] 确认 `UploadAnalysisWorker` 按分组逐个提交
- [x] 核对请求字段与 mistake proto 的一致性
- [x] 核对 `sourceUploadId` 是否贯穿日志和调用链
- [x] 核对调用失败后是否只影响当前分组
- [x] 确认提交前调用 `IsMistakeServiceAvailableAsync` 健康检查

## 文档任务

- [x] 在顶层 `Integration.md` 中保留该功能点入口
- [x] 在 `KeyFlows.md` 中维持与本功能点一致的时序描述

## 验证任务

- [x] 验证单分组成功提交
- [x] 验证多分组部分失败不互相阻断
- [x] 验证相同 `sourceUploadId` 重复提交的幂等表现
- [x] 验证 Mistake 服务不可用时跳过提交
