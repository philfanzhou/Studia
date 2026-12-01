# SubmitMistakeUpload — 测试说明

## 重点测试场景

- 单分组成功提交到 mistake
- 多分组提交时其中一组失败，其他组继续
- `comments` 为空时仍可正常提交
- gRPC 超时或服务不可达时，异常可被 Worker 捕获
- 相同 `sourceUploadId` 重复调用时表现为幂等

## 建议测试层级

- 单元测试：Mock `IUploadDispatcher`，验证 Worker 调度逻辑
- 集成测试：验证 gRPC 请求字段映射正确
- 契约测试：校验 student 与 mistake proto 一致

## 已实现单元测试

- `UploadAnalysisWorkerTests` 中已有 Worker 调度逻辑测试
- `ProcessRecord_WhenMistakeUnavailable_ShouldSkipSubmission` — Mistake 服务不可用时跳过提交
- `GrpcUploadDispatcher` 的 `SubmitMistakeUploadAsync` 映射测试

## 关键断言

- 请求字段完整
- `imagePaths` 顺序不乱
- 错误只影响当前分组
- 成功响应可读出 `created_item_ids`
