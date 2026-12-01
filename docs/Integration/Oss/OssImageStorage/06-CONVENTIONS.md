# OssImageStorage — 约定

## 命名约定

- 功能块名：`Oss`
- 功能点名：`OssImageStorage`
- 方向始终标注为 `student -> OSS`

## 交互约定

- 只通过 IOssService 接口交互
- OSS 不是业务真相源，引用关系才是
- `DeleteOssObject` 当前未做 bucket 级保护
- `MoveOssObject` 不允许目标 bucket 为 Uploads
- 开发环境使用 LocalFileOssService
- `IOssService.DeleteAsync` 自动清理关联缩略图（oss-path-autonomy）
- GetPresignedUrl 路径前缀校验仅允许 `uploads/` 和 `mistakes/`

## 缩略图路径约定（oss-path-autonomy）

- 缩略图与原图同目录，路径格式 `{dirname}/{stem}_{size}.jpg`
- 示例：原图 `uploads/2025/06/14/abc/image.jpg` → 缩略图 `uploads/2025/06/14/abc/image_small.jpg`
- 旧规则（已废弃）：缩略图存储在 `uploads/thumbnails/{path}_{size}.jpg`
- 缩略图生成逻辑使用 `ThumbnailHelper.GetOrGenerateThumbnailAsync`
- `GetThumbnailPath` 私有方法已删除，改用 `ThumbnailHelper.GetThumbnailPath`
- Student 启动时清理 `uploads/thumbnails/` 下的旧缩略图（一次性迁移）

## 日志约定

- 记录操作类型、对象路径、操作结果
- 不记录图片二进制内容
- OSS 操作耗时超过阈值时记录 warning

## OSS 地址配置约定

- `OssOptions.InternalEndpoint` 使用 `host:port` 格式；协议由 `InternalSecure` 决定
- `OssOptions.PublicBaseUrl` 为可选绝对 HTTP/HTTPS URL，可包含公共路径前缀
- 当前公共值为 `https://study.example.org/oss`，对应 User Web Nginx 的 `/oss/` location
- 公共 authority 参与 S3 签名；不得先按内部 Host 签名后再替换域名
- 开发环境使用 `LocalFileOssService` 时不读取这些 S3 地址
