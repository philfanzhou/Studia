# 启动与调试 (RunAndDebug)

## 启动服务

```bash
cd src/services/ruoyu.student/src/Host
dotnet run
```

服务监听端口：**5005**（HTTP/2，Kestrel）

启动后访问 `http://localhost:5005/` 应看到 `"Student Learning gRPC Service is running."`

## 健康检查

gRPC 健康检查端点：`http://localhost:5005/`（标准 gRPC Health Checking Protocol）

HTTP 健康检查：`http://localhost:5005/`

## gRPC 反射与调试

如需使用 gRPC 反射工具（如 grpcurl、grpcui），需确认服务是否已启用 gRPC 反射。当前代码中未注册反射服务。

### grpcurl 示例

```bash
# 列出服务（需启用反射）
grpcurl -plaintext localhost:5005 list

# 调用方法
grpcurl -plaintext -d '{"identity_account_id": "test-user"}' localhost:5005 StudentManagementGrpcService/GetStudentsByIdentityAccountId
```

## 调试配置

### launchSettings.json

项目已配置 `http` profile：
- 端口：5005
- 环境：Development
- 不启动浏览器

### 日志级别

`appsettings.json` 默认配置：

| 类别 | 级别 |
|------|------|
| Default | Information |
| Microsoft.AspNetCore | Warning |
| Microsoft.EntityFrameworkCore | Warning |
| Grpc | Information |

开发时如需查看 EF Core SQL 日志，将 `Microsoft.EntityFrameworkCore` 改为 `Information`。

## 常见问题

### gRPC 消息过大

服务已配置 `MaxReceiveMessageSize` 和 `MaxSendMessageSize` 为 100MB。如仍遇到消息大小限制，检查客户端配置。

### 下游服务不可达

Emenda（:5007，外部仓库，原 Mistake 服务，ADR-0031）和 homework（:5009）服务未启动时，相应 HTTP 调用会失败。这不影响服务启动，但上传分析链路中的错题轮询采集/作业分发改由各服务自行重试。
