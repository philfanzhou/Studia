# UserPortalImageUpload — 测试说明

## 重点测试场景

- 正常上传图片并创建记录（建议不超过 9 张，为 VL 分析能力边界）
- staging 路径无效时 student 返回失败
- 重复图片被 student 去重拒绝
- student 成功后 staging 被清理或迁移
- student 失败时 portal 不返回伪成功

## 建议测试层级

- 接口测试：验证 portal 到 student 的 gRPC 调用
- 集成测试：验证 staging 到最终路径的处理
- 回归测试：验证上传成功后分析链路被触发

## 关键断言

- 返回稳定上传记录 ID
- portal 不持久化上传真相
- 上传状态以 student 返回结果为准

## UploadImagesByPaths gRPC 接口参数校验 UT

测试文件：`test/GrpcService/StudentLearningGrpcServiceTests.cs`

### UT-UploadByPaths-01 空路径列表
- **Given**：`UploadImagesByPathsRequest` 的 `StagingPaths` 为空列表
- **When**：调用 `UploadImagesByPaths`
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`，消息包含 "At least one staging path is required"

### UT-UploadByPaths-02 空 StudentId
- **Given**：`UploadImagesByPathsRequest` 的 `StudentId` 为空
- **When**：调用 `UploadImagesByPaths`
- **Then**：抛出 `RpcException`，`StatusCode == InvalidArgument`，消息包含 "StudentId is required"

### UT-UploadByPaths-03 无效 objectPath（非 staging 路径格式）
- **Given**：`StagingPaths` 包含不以 `uploads/staging/` 开头的路径（如 `mistakes/xxx.jpg` 或随机字符串）
- **When**：调用 `UploadImagesByPaths`
- **Then**：领域服务 `UploadImagesFromStagingAsync` 被调用，OSS 下载失败时返回 `Success == false`；若路径格式校验在 gRPC 层拦截则返回 `InvalidArgument`

### UT-UploadByPaths-04 OSS 上传失败回滚
- **Given**：`IOssService.CopyObjectAsync` 在第 2 张图片抛出 `IOException`
- **When**：调用 `UploadImagesByPaths`（含 3 个 staging 路径）
- **Then**：方法抛出异常；数据库中无新记录；第 1 张成功复制的 OSS 文件已触发 `DeleteAsync`（回滚）；staging 路径被 `DeleteAsync` 清理

### UT-UploadByPaths-05 指纹去重逻辑 — 同批次重复
- **Given**：`StagingPaths` 包含 2 个指向相同图片内容的路径；mock `IOssService.DownloadAsync` 对两个路径返回相同字节
- **When**：调用 `UploadImagesByPaths`
- **Then**：`response.Success == false`；`response.Duplicates.Count >= 1`；`AddRangeAsync` 未被调用

### UT-UploadByPaths-06 指纹去重逻辑 — 跨批次重复
- **Given**：历史已有 hash="hA" 的指纹记录（属于同一 studentId）
- **When**：调用 `UploadImagesByPaths`（staging 路径下图片 hash="hA"）
- **Then**：`response.Success == false`；`response.Duplicates[0].UploadRecordId != ""`（非空，指向历史记录）

### UT-UploadByPaths-07 正常上传成功
- **Given**：有效 `StudentId`，2 个有效 staging 路径，OSS 操作正常，无重复
- **When**：调用 `UploadImagesByPaths`
- **Then**：`response.Success == true`；`response.Record` 非空；`response.Record.Status == Pending`；staging 路径被 `DeleteAsync` 清理
