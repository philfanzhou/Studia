# OssImageStorage — 测试说明

## 重点测试场景

- 上传图片到 OSS 并验证可下载
- 从 OSS 下载图片用于 VL 分析
- 删除已消费图片
- uploads bucket 删除被拒绝
- FingerprintCleanupWorker 定期清理
- OSS 删除失败时不破坏业务数据
- LocalFileOssService 开发环境替代

## 建议测试层级

- 单元测试：Mock IOssService，验证业务逻辑
- 集成测试：验证 S3OssService 的实际上传下载
- 回归测试：验证清理 Worker 不误删有效文件

## 关键断言

- 上传后可下载
- 删除后不可下载
- uploads bucket 对象可被删除（当前未做 bucket 级保护）
- 业务数据与 OSS 状态一致

## StageImage gRPC 接口单元测试（验证 SPEC FR-10）

测试文件：`test/GrpcService/StudentLearningGrpcServiceTests.cs`

### UT-StageImage-01 正常上传

- **Given**：`StageImageRequest` 包含有效 `image_data` 字节，`IOssService.UploadAsync` 返回 staging 路径。
- **When**：调用 `StageImage`。
- **Then**：`response.Success == true`；`response.StagingPath` 非空；`UploadAsync` 被调用一次，参数含 `OssBucket.Uploads` 和 `staging/` 前缀的 folder。

### UT-StageImage-02 空数据

- **Given**：`StageImageRequest` 的 `image_data` 为空（`IsEmpty == true`）。
- **When**：调用 `StageImage`。
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`。

### UT-StageImage-03 OSS 上传失败

- **Given**：`IOssService.UploadAsync` 抛出异常。
- **When**：调用 `StageImage`。
- **Then**：`response.Success == false`；`response.ErrorMessage` 包含 "暂存上传失败"。

## MigrateImagesToMistake gRPC 接口单元测试（验证 SPEC FR-12）

测试文件：`test/GrpcService/StudentLearningGrpcServiceTests.cs`

### UT-Migrate-01 单文件迁移

- **Given**：`MigrateImagesToMistakeRequest` 包含一个 `uploads/` 前缀路径；`CopyObjectAsync` 和 `DeleteAsync` 均成功。
- **When**：调用 `MigrateImagesToMistake`。
- **Then**：`results.Count == 1`；`results[0].Success == true`；`results[0].NewPath` 将 `uploads/` 替换为 `mistakes/`；`CopyObjectAsync` 和 `DeleteAsync` 各被调用一次。

### UT-Migrate-02 多文件迁移

- **Given**：`MigrateImagesToMistakeRequest` 包含多个 `uploads/` 前缀路径。
- **When**：调用 `MigrateImagesToMistake`。
- **Then**：`results.Count == N`；所有 `results[i].Success == true`；每个路径均被迁移。

### UT-Migrate-03 非 uploads 前缀路径

- **Given**：`MigrateImagesToMistakeRequest` 包含不以 `uploads/` 开头的路径。
- **When**：调用 `MigrateImagesToMistake`。
- **Then**：对应 `result.Success == false`；`result.ErrorMessage` 包含 "uploads/"；`CopyObjectAsync` 未被调用。

### UT-Migrate-04 复制失败部分失败

- **Given**：`CopyObjectAsync` 对某个路径抛出异常。
- **When**：调用 `MigrateImagesToMistake`。
- **Then**：对应 `result.Success == false`；`result.ErrorMessage` 非空；其他路径不受影响。

### UT-Migrate-05 删除失败仍返回成功

- **Given**：`CopyObjectAsync` 成功，`DeleteAsync` 抛出异常。
- **When**：调用 `MigrateImagesToMistake`。
- **Then**：对应 `result.Success == true`；`result.NewPath` 正确；源文件删除失败仅记录警告日志。

## 现有测试映射（到 SPEC 功能要求）

| 测试方法 | 验证 SPEC 项 |
| --- | --- |
| `StageImage_WithValidData_ShouldUploadAndReturnPath` | FR-10 |
| `StageImage_WithEmptyData_ShouldReturnError` | FR-10 |
| `StageImage_WhenOssUploadFails_ShouldReturnError` | FR-10 |
| `MigrateImagesToMistake_WithSinglePath_ShouldCopyAndDelete` | FR-12 |
| `MigrateImagesToMistake_WithMultiplePaths_ShouldMigrateAll` | FR-12 |
| `MigrateImagesToMistake_WithNonUploadsPath_ShouldReturnError` | FR-12 |
| `MigrateImagesToMistake_WhenCopyFails_ShouldReturnPartialFailure` | FR-12 |
| `MigrateImagesToMistake_WhenDeleteFails_ShouldStillReturnSuccess` | FR-12 |
