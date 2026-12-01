# 本地环境搭建 (LocalSetup)

## 前置依赖

| 依赖 | 用途 | 版本要求 |
|------|------|----------|
| .NET SDK | 编译运行 | 10.0 |
| PostgreSQL | 数据库 | 12+ |
| SeaweedFS | OSS 存储 | 可选，可用本地文件系统替代 |

## 数据库配置

在 `appsettings.json` 或环境变量中配置连接字符串：

```json
{
  "ConnectionStrings": {
    "StudentDb": "Host=localhost;Port=5432;Database=ruoyu_study_student;Username=phil"
  }
}
```

连接串由 `SharedPostgreSqlConnectionStringFactory.BuildOrFallback` 构建：优先从 Consul 共享配置合成生产连接串，无法合成时回退到本地 `ConnectionStrings:StudentDb`。

### 数据库初始化

服务启动时自动执行迁移（`DatabaseInitializer.InitializeAsync`），无需手动运行迁移命令。

## OSS 配置

### S3 模式（默认）

```json
{
  "Oss": {
    "InternalEndpoint": "localhost:8333",
    "InternalSecure": false,
    "AccessKey": "",
    "SecretKey": "",
    "BucketName": "ruoyu-study",
    "PublicBaseUrl": "https://study.example.org/oss"
  }
}
```

本地直连时可将 `PublicBaseUrl` 留空，让预签名地址使用 `InternalEndpoint`；接入共享
Consul 后，上述键由 `config/ruoyu/shared.json` 覆盖。

### 本地文件系统模式

设置环境变量 `USE_LOCAL_OSS=1`，可选设置 `OSS_LOCAL_PATH`（默认 `data/oss`）。

## 下游服务地址

Student 不调用 Mistake 或 Homework：Mistake 通过 HTTP 轮询 Student（`GetProcessingUploadRecords` 等），Student 出站下游为 Lexarbor（`:5008`）与 Doctheca（`:5012`）。端口与调用方向见 [PROJECT.md](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/PROJECT.md)。

## 指纹清理 Worker 配置

```json
{
  "FingerprintCleanup": {
    "IntervalHours": 6,
    "CompletedRetentionDays": 30,
    "FailedRetentionDays": 7,
    "ReturnedRetentionDays": 30,
    "StalePendingRetentionDays": 7,
    "BatchSize": 500
  }
}
```
