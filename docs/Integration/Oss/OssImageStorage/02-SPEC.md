# OssImageStorage — 详细需求规格

## 功能概述

本功能点定义 `ruoyu.student` 如何通过 `IOssService` 与 OSS 交互，管理学生图片的完整生命周期，并通过 gRPC 接口代理 BFF 层的 OSS 操作。

## 功能要求

- FR-01：student 必须通过 `IOssService` 接口与 OSS 交互，不直接依赖 S3 或本地文件系统 API
- FR-02：上传图片时，先写入 staging 区域，再由 student 迁移到 uploads bucket 的最终路径
- FR-03：VL 分析时，student 从 OSS 下载图片进行内容读取
- FR-04：审核完成后，student 删除已消费的图片文件
- FR-05：FingerprintCleanupWorker 按配置的保留策略定期清理过期记录和关联 OSS 文件
- FR-06：管理员可列出指定 bucket 的对象、删除非 uploads 对象、移动对象到其他 bucket
- FR-07：uploads bucket 的对象不能通过 `DeleteOssObject` 直接删除
- FR-08：OSS 删除失败时，业务记录清理需有补偿策略
- FR-09：开发环境可使用 `LocalFileOssService` 替代 S3
- FR-10：StageImage gRPC 接口接收 BFF 层图片字节数据，暂存到 `uploads/staging/{partId}/upload.jpg`
- FR-11：GetPresignedUrl 接口根据对象路径和 size 参数生成预签名 URL，支持缩略图；路径前缀校验仅允许 `uploads/` 和 `mistakes/`；缩略图与原图同目录，路径格式 `{dirname}/{stem}_{size}.jpg`；若 `OssOptions.PublicBaseUrl` 非空，使用其公共 authority 生成签名，并在返回地址中加入其路径前缀
- FR-12：MigrateImagesToMistake gRPC 接口将 uploads/ 路径下的图片复制到 mistakes/ 并删除源文件

## 验收标准

- AC-FR-01：生产环境使用 S3OssService，开发环境可切换到 LocalFileOssService
- AC-FR-02：上传图片成功后可从 OSS 下载
- AC-FR-03：删除图片后 OSS 中对应文件被移除
- AC-FR-04：过期记录清理时关联 OSS 文件被删除
- AC-FR-10：StageImage 接收图片数据后写入 staging 路径，返回 staging_path
- AC-FR-11：GetPresignedUrl 检查对象存在后生成预签名 URL，size 参数传递给缩略图逻辑；路径前缀校验拒绝非 `uploads/` 和 `mistakes/` 开头的路径；缩略图路径格式为 `{dirname}/{stem}_{size}.jpg`；PublicBaseUrl 非空时返回公共 authority 和路径前缀，签名参数保持不变
- AC-FR-12：MigrateImagesToMistake 将源文件复制到 mistakes/ 路径，删除源文件，返回新旧路径映射

## 非功能要求

- 可靠性：OSS 操作失败不应破坏业务数据一致性
- 可观测性：OSS 操作应有日志记录
- 可替换性：IOssService 抽象允许切换底层实现
- 性能：大文件操作应有超时控制
- 安全性：BFF 层不持有 OSS 凭证，所有 OSS 操作通过 Student 服务代理
