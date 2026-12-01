# OssImageStorage — 设计说明

## 目录位置

```text
src/services/ruoyu.student/docs/Integration/Oss/OssImageStorage/
├── 01-FEATURE.md
├── 02-SPEC.md
├── 03-DESIGN.md
├── 04-TASKS.md
├── 05-TESTS.md
└── 06-CONVENTIONS.md
```

## 交互双方

- 调用方：`ruoyu.student`（内部使用）、BFF 层（通过 gRPC 代理）
- 被调用方：OSS / SeaweedFS
- 协议/方式：`IOssService`（S3 兼容 API 或本地文件系统）
- 配置：appsettings.json Oss 节

## 推荐实现边界

- `IOssService` 负责抽象 OSS 操作
- `S3OssService` 负责生产环境的 S3 兼容操作
- `LocalFileOssService` 负责开发环境的本地文件操作
- student 不关心 OSS 底层实现细节
- BFF 层通过 gRPC 接口（StageImage/GetPresignedUrl/MigrateImagesToMistake）代理 OSS 操作

## 数据流

1. 上传图片：portal 通过 StageImage gRPC -> student 写 staging -> 保存到 uploads bucket 最终路径 -> 清理 staging
2. 图片读取：portal 调用 GetPresignedUrl -> student 使用 PublicBaseUrl 的公共 authority 生成预签名 URL并加入公共路径前缀 -> portal 302 重定向
3. VL 分析：student 从 OSS 下载图片 -> 压缩 -> 发送给 VL Provider
4. 审核迁移：mistake 通过 MigrateImagesToMistake gRPC -> student CopyObject + DeleteObject
5. 审核清理：mistake 回调 -> student 删除已消费图片 -> OSS 删除文件
6. 定期清理：FingerprintCleanupWorker -> 删除过期记录 -> 删除关联 OSS 文件
7. 管理员维护：列出对象 -> 对比已注册路径 -> 删除僵尸文件

## gRPC 代理接口

### StageImage

```
BFF (upload-part) → StudentLearningGrpcService.StageImage(partId, imageData, contentType)
  → IOssService.UploadAsync(imageData, "upload.jpg", contentType, OssBucket.Uploads, $"staging/{partId}")
  → 返回 { staging_path }
```

### GetPresignedUrl

```
BFF (get-image) → StudentLearningGrpcService.GetPresignedUrl(objectPath, expirySeconds, size)
  → 路径前缀校验：objectPath 必须以 uploads/ 或 mistakes/ 开头
  → IOssService.ObjectExistsAsync(objectPath)
  → if size != null && size != "full":
       ThumbnailHelper.GetOrGenerateThumbnailAsync(objectPath, size)
         → thumbnailPath = ThumbnailHelper.GetThumbnailPath(objectPath, size)
         → if IOssService.ObjectExistsAsync(thumbnailPath): 返回 thumbnailPath
         → else: 下载原图 → Common GuardedImageDecoder 缩放 → 上传缩略图 → 返回 thumbnailPath
       IOssService.GeneratePresignedUrlAsync(thumbnailPath, expirySeconds)
  → else:
       IOssService.GeneratePresignedUrlAsync(objectPath, expirySeconds)
  → if PublicBaseUrl 非空:
       使用其 scheme+authority 生成签名，再加入其 path 前缀，保留签名 query string
  → 返回 { url }
```

#### 内部地址与 PublicBaseUrl

`OssOptions.InternalEndpoint` 用于后端实际 S3 操作；`OssOptions.PublicBaseUrl` 用于生成浏览器可访问的预签名地址。两者由不同的 MinIO 客户端承担，不能在签名生成后替换 Host。

| 配置项 | 说明 | 示例 |
|--------|------|------|
| `Oss:InternalEndpoint` | 后端实际连接的 S3 地址 | `10.20.30.40:8333` |
| `Oss:InternalSecure` | 内部 S3 连接是否使用 HTTPS | `false` |
| `Oss:PublicBaseUrl` | 浏览器使用的公共预签名基础 URL | `https://study.example.org/oss` |

替换规则：
- 签名使用的对象 URL：`https://study.example.org/ruoyu-study/mistakes/xxx/image.jpg?X-Amz-Algorithm=...`
- 返回给浏览器的 URL：`https://study.example.org/oss/ruoyu-study/mistakes/xxx/image.jpg?X-Amz-Algorithm=...`
- User Web Nginx strip `/oss/` 后转发，并保留公共 Host，使 SeaweedFS 收到与签名一致的 Host 和对象路径

> `PublicBaseUrl` 为空时，预签名 URL 使用 `InternalEndpoint`。

#### 缩略图路径规则（oss-path-autonomy 变更）

缩略图与原图同目录，路径格式为 `{dirname}/{stem}_{size}.jpg`：

| 原图路径 | 缩略图路径（size=small） |
|----------|--------------------------|
| `uploads/2025/06/14/abc/image.jpg` | `uploads/2025/06/14/abc/image_small.jpg` |
| `mistakes/2025/06/14/def/photo.png` | `mistakes/2025/06/14/def/photo_small.jpg` |

> **旧规则（已废弃）**：缩略图存储在 `uploads/thumbnails/{path}_{size}.jpg`（如 `uploads/thumbnails/2025/06/14/abc/image_small.jpg`），与原图不在同目录。

#### oss-path-autonomy 变更记录

| 变更项 | 说明 |
|--------|------|
| `GetThumbnailPath` 私有方法 | 已删除，改用 `ThumbnailHelper.GetThumbnailPath` |
| 缩略图生成逻辑 | 改用 `ThumbnailHelper.GetOrGenerateThumbnailAsync` |
| `IOssService.DeleteAsync` | 现在自动清理关联缩略图，无需手动处理 |
| 路径前缀校验 | Student 服务允许 `uploads/` 和 `mistakes/` 前缀 |
| 旧缩略图迁移 | Student 启动时会清理 `uploads/thumbnails/` 下的旧缩略图（一次性迁移） |

### MigrateImagesToMistake

```
Mistake (review) → StudentLearningGrpcService.MigrateImagesToMistake(sourcePaths)
  → 遍历 sourcePaths:
    → newPath = "mistakes" + sourcePath.Substring("uploads".Length)
    → IOssService.CopyObjectAsync(sourcePath, newPath)
    → IOssService.DeleteAsync(sourcePath)
  → 返回 { results: [{ source_path, new_path, success }] }
```

## 错误处理

- OSS 上传失败：上传记录创建失败，返回错误
- OSS 下载失败：VL 分析失败，记录标记为 Failed
- OSS 删除失败：记录错误日志，保留补偿能力
- staging 清理失败：不影响主流程
- GetPresignedUrl 对象不存在：返回 gRPC NOT_FOUND
- MigrateImagesToMistake 单文件失败：记录错误，继续处理其他文件

## 边界决策

- OSS 只保存对象，不是业务真相来源
- 业务记录和指纹归 student 数据库
- 清 OSS 文件不能替代清业务记录，反之亦然
- `DeleteOssObject` 当前未做 bucket 级保护，uploads bucket 的对象也可被删除
- `MoveOssObject` 不允许目标 bucket 为 Uploads
- BFF 层不持有 OSS 凭证，所有 OSS 操作通过 Student 服务 gRPC 代理
- Mistake 服务不直接操作 OSS，通过 MigrateImagesToMistake gRPC 代理
- `IOssService.DeleteAsync` 自动清理关联缩略图（缩略图与原图同目录，按 `{stem}_{size}.jpg` 命名规则匹配），无需手动处理
- GetPresignedUrl 路径前缀校验：Student 服务允许 `uploads/` 和 `mistakes/` 前缀
- Student 启动时清理 `uploads/thumbnails/` 下的旧缩略图（一次性迁移，oss-path-autonomy）
- `OssOptions.PublicBaseUrl` 非空时，`GetPresignedUrlAsync` 使用公共 authority 签名并加入公共路径前缀；仓库内由 User Web Nginx 唯一代理 `/oss/`
