# ruoyu.student — 服务级设计

> 本文档描述 `ruoyu.student` 的服务级架构和统一约束。
> 详细设计已下沉到 [modules/](../modules/) 各功能点文档中。
> 跨服务设计见 [Integration.md](./Integration.md)。

## 1. 分层架构

```text
+---------------------------------------------------+
|  Host (Ruoyu.Study.Student.Host)                  |
|  - ASP.NET Core WebAPI 服务器（HTTP 端点）          |
|  - Consul KV 配置加载                               |
|  - 依赖注入配置                                     |
|  - 后台 Worker：                                    |
|    - ImageClassificationWorker                      |
|    - FingerprintCleanupWorker                       |
|  - 健康检查                                         |
+---------------------------------------------------+
|  Service (Ruoyu.Study.Student.Service)            |
|  - HTTP 端点实现                                    |
|  - 请求/响应映射（手动映射）                        |
|  - 输入验证                                         |
+---------------------------------------------------+
|  Domain (Ruoyu.Study.Student.Domain)              |
|  - 领域模型                                         |
|  - 领域服务 (业务逻辑)                               |
|  - 仓储接口                                         |
+---------------------------------------------------+
|  Database (Ruoyu.Study.Student.Database)          |
|  - Entity Framework Core DbContext                 |
|  - 实体配置                                         |
|  - 仓储实现                                         |
|  - 工作单元                                         |
+---------------------------------------------------+
```

> 注：gRPC 层（Contract / proto）已按 [ADR-001](./ADR-001-student-webapi-only.md) 下线，当前为 WebAPI-Only 架构。

## 2. 项目依赖关系

```text
Host --> Service --> Domain
 |       |          |
 |       |          v
 |       +----> Database --> Domain
 |                  |
 |                  v
 +----------> Ruoyu.Study.Common
 +----------> Ruoyu.Study.Consul.Shared
```

## 3. 职责划分

| 项目 | 职责 |
|------|------|
| Domain | 定义领域模型、业务逻辑和仓储接口，不依赖具体技术实现 |
| Database | 实现仓储接口，提供 EF Core 和 PostgreSQL 的数据访问 |
| Service | 实现 HTTP 端点，处理请求映射、验证并调用领域服务 |
| Host | 应用程序入口，配置 Consul、依赖注入、中间件、后台 Worker 和启动服务 |

## 4. HTTP 端点概览

本服务遵循 [ADR-001](./ADR-001-student-webapi-only.md) WebAPI-Only 决策，全部通过 HTTP 端点暴露能力。路由按业务域分组：

| 域 | 路由前缀 | 主要能力 |
|----|---------|---------|
| Student CRUD | `/api/students` | 学生档案管理 |
| User Account | `/api/students/{id}/accounts` | Identity 账户映射 |
| Open Subjects | `/api/students/{id}/subjects` | 开放学科管理 |
| Image Upload | `/api/students/{id}/uploads` + `/api/uploads` | 图片上传、查询、删除、状态管理 |
| OSS Proxy | `/api/oss` | OSS 代理操作 |

> **OSS 代理模式**：Student 服务作为 OSS 代理，BFF 层（User/Teacher Portal）不持有 OSS 凭证。

> **UnderReview 状态锁定**：当 UploadRecord 处于 UnderReview 状态时，学生端操作（删除记录、移除图片、追加图片）被阻止，防止学生修改正在被教师审核的记录。

## 5. 数据模型概览

数据库事实源见 [database/](../database/README.md)。以下仅列出核心实体：

| 实体 | 说明 | 详细文档 |
|------|------|----------|
| student_profile | 学生档案 | [database/tables/student_profile.md](../database/tables/student_profile.md) |
| student_user_mapping | 学生与 Identity 账户映射 | [database/tables/student_user_mapping.md](../database/tables/student_user_mapping.md) |
| student_open_subjects | 学生开放学科 | [database/tables/student_open_subjects.md](../database/tables/student_open_subjects.md) |
| image_upload_record | 图片上传记录 | [database/tables/image_upload_record.md](../database/tables/image_upload_record.md) |
| image_fingerprint | 图片指纹 | [database/tables/image_fingerprint.md](../database/tables/image_fingerprint.md) |

## 6. 技术栈

| 组件 | 技术 | 版本 |
|------|------|------|
| 框架 | .NET | 10.0 |
| 通信 | HTTP (ASP.NET Core WebAPI) | - |
| 配置中心 | Consul KV (Ruoyu.Study.Consul.Shared) | - |
| ORM | Entity Framework Core | 10.0.13 |
| 数据库 | PostgreSQL | (通过 Npgsql 10.0.3) |
| 映射 | 手动映射（MapToDto / MapToUploadRecordDto） | - |
| 图片处理 | Magick.NET-Q8-AnyCPU（由 Common 封装） | 15.0.0 |
| 测试 | xUnit + Moq | 2.6.6 |

## 7. 数据库

本服务使用 PostgreSQL（Npgsql）作为唯一数据库，连接串由 `SharedPostgreSqlConnectionStringFactory.BuildOrFallback` 构建：优先从 Consul 共享配置（`PostgreSql:Host`/`Port`/`Username`/`Password` + `Database:Name`）合成生产连接串，无法合成时回退到本地 `ConnectionStrings:Default`。

后台 Worker：
- `ImageClassificationWorker`：上传图片分类
- `FingerprintCleanupWorker`：指纹清理

VL 分析器未配置时，上传记录直接标记为 UnderReview。

## 8. 本文档边界

本文件只保留服务级架构和统一约束。以下内容已下沉：

- 详细数据模型 → [database/](../database/README.md)
- 上传分析流程已迁移到 Mistake 服务模块文档（现随服务位于外部仓库 Emenda，ADR-0031）
- 图片迁移与清理 → [modules/ImageUpload/](../modules/ImageUpload/)
- 跨服务边界 → [Integration.md](./Integration.md)
