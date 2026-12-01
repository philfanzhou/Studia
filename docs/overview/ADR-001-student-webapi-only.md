# ADR-001：Student 服务目标态为 WebAPI-Only（冻结决策）

## 状态

已接受（Accepted） — 2026-07-12

## 背景

ruoyu.student 服务当前是**纯 gRPC 服务**：

- 32 个 RPC 方法通过 `StudentLearningGrpcService`（proto）+ `StudentLearningServiceImpl`（796 行）暴露
- 端口 5005 仅 HTTP2 gRPC，无 HTTP 业务端点
- 无 JWT 认证（鉴权全靠 BFF 层）
- 4 个 portal（user/teacher/assistant/admin）全部通过 gRPC client 调用
- mistake 服务通过 gRPC client 调用 student 的 3 个 RPC

此前 student 一直是纯 gRPC，未做协议收敛。本 ADR 冻结 WebAPI-Only 目标态。

## 决策

**student 服务目标态为 WebAPI-Only**：全部 32 个 API 通过 HTTP 暴露，gRPC 端口 5005 下线。

## 约束

| ID | 约束 |
|----|------|
| C1 | **所有 32 个 RPC 1:1 迁移为 HTTP 端点**，路由按业务域分组。|
| C2 | **业务逻辑保留在 DomainService**（ImageUploadDomainService / StudentProfileDomainService / StudentUserMappingDomainService / StudentOpenSubjectDomainService），HTTP 端点只做协议适配。|
| C3 | **proto 生成的 DTO 迁移为 C# record/class**，放在 Domain.Models 或 Service.Dtos 中。|
| C4 | **proto 枚举（Grade / UploadStatus）迁移为 C# 枚举**，放在 Domain.Models 中（如已有则复用）。|
| C5 | **mistake→student 的 3 个 gRPC 调用改为 HTTP**（CreateReturnedRecord / GetProcessingUploadRecords / RemoveProcessedImages）。|
| C6 | **4 个共享 BFF 库从 gRPC client 改为 HTTP client**（MistakeBff.HttpClients 删除 proto，改用 HttpClient）。|
| C7 | **4 个 portal 的 gRPC client 注册改为 HttpClient 注册**。|
| C8 | **不补充 JWT 认证**，鉴权仍在 BFF 层。|
| C9 | **gRPC 下线后**：`AddGrpc()` / `MapGrpcService<>()` 移除；`student.proto` 删除；端口 5005 下线；Contract 项目删除。|

## 路由设计

32 个端点按 5 个业务域分组：

| 域 | 端点数 | 路由前缀 |
|----|--------|---------|
| Student CRUD | 5 | `/api/students` |
| User Account | 5 | `/api/students/{id}/accounts` |
| Open Subjects | 3 | `/api/students/{id}/subjects` |
| Image Upload | 17 | `/api/students/{id}/uploads` + `/api/uploads` |
| OSS Proxy | 2 | `/api/oss` |

## 影响范围

| 组件 | 改动 |
|------|------|
| student 服务 | 删除 gRPC 层，新建 HTTP 端点层，删除 Contract 项目 |
| mistake 服务 | gRPC client → HttpClient（3 个调用点）|
| user_portal | gRPC client → HttpClient（本地 Controller + 共享库）|
| teacher_portal | gRPC client → HttpClient（共享库）|
| assistant_portal | gRPC client → HttpClient（共享库）|
| Ruoyu.Admin | gRPC client → HttpClient（5 个本地 Controller）|
| MistakeBff.HttpClients | 删除 proto 编译，改为纯 DTO 共享库或删除 |
| MistakeReviewBff.Shared | gRPC client → HttpClient |
| MistakeUploadBff.Shared | gRPC client → HttpClient |
| PortalAuthBff.Shared | gRPC client → HttpClient |

## 迁移策略

分阶段提交：
1. **Phase 1**：student 服务端 gRPC→WebAPI（含 HTTP 端点创建 + gRPC 删除）
2. **Phase 2**：4 个共享 BFF 库 + 4 个 portal 改造为 HTTP client
3. **Phase 3**：mistake→student 调用改为 HTTP
