# OssImageStorage — 任务拆解

## 开发任务

- [x] 确认 `IOssService` 的所有调用点（已确认：StudentManagementGrpcServiceImpl 使用 ListObjectsWithBucketAsync/DeleteAsync/CopyObjectAsync；ImageUploadDomainService 使用 UploadAsync/DownloadAsync/CopyObjectAsync/DeleteAsync；FingerprintCleanupWorker 使用 DeleteAsync）
- [x] 核对 staging 到最终路径的迁移逻辑（已确认：UploadImagesFromStagingAsync 先 DownloadAsync 计算 hash，再 CopyObjectAsync 到 uploads/ 最终路径，再 SafeDeleteOssFilesAsync 清理 staging）
- [x] 核对 FingerprintCleanupWorker 的保留策略配置（已确认：FingerprintCleanupOptions 含 IntervalHours=6, CompletedRetentionDays=30, FailedRetentionDays=7, ReturnedRetentionDays=30, StalePendingRetentionDays=7, BatchSize=500）
- [x] 核对 uploads bucket 的保护机制（已确认：DeleteOssObject RPC 检查 object_path 以 uploads/ 开头则抛 InvalidArgument；MoveOssObject 不允许目标 bucket 为 Uploads）
- [x] 核对 OSS 删除失败时的补偿策略（已确认：ImageUploadDomainService.SafeDeleteOssFileAsync 和 FingerprintCleanupWorker.SafeDeleteOssFilesAsync 均为 try/catch 静默吞掉异常并记录 Warning 日志，数据库先行清理，OSS 孤儿文件可由运维手动清理）

## 文档任务

- [ ] 保持本功能点与 `DataOwnership.md` 的 OSS 数据归属描述一致
- [ ] 保持本功能点与 `Integration.md` 的 OSS 边界描述一致

## 验证任务

- [ ] 验证上传图片到 OSS
- [ ] 验证从 OSS 下载图片
- [ ] 验证删除 OSS 文件
- [ ] 验证 uploads bucket 保护
- [ ] 验证定期清理逻辑
