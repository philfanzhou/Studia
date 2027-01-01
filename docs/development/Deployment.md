# 部署与运维

- [Student tutoring storage and private API](../modules/Tutoring.md#internal-api-and-persistence)
- Deploy migration `20261226010000_AddTutoringSoftDeletion` and update all readers before using [administrator soft deletion](../modules/Tutoring.md#administrator-soft-deletion-and-recovery). Older binaries ignore visibility flags and can expose hidden history. Back up PostgreSQL and SeaweedFS together. After the first transition the migration refuses downgrade while audit rows exist. Prefer a forward fix. Verify delete, hidden transcript and photo denial, restore and history readback with a synthetic learner.

- [MCP 接入、SignaCore 管理员登录与密钥管理](../modules/AgentAccess.md)
- [Analysis archive credentials and scopes](../modules/AnalysisArchive.md#access)

## 构建与部署

- Dockerfile：`src/Host/Dockerfile`
- Set `STUDIA_IMAGE` to a published Studia image tag or digest before starting. Supply PostgreSQL and OSS credentials through the deployment configuration.
- 部署脚本：`start.sh`

## 配置项

### 配置加载策略

Student 服务采用 Consul KV 作为共享基础设施配置源，与 Doctheca（原 DocLibrary，已迁出，ADR-0012）/ Homework 服务保持一致。启动时通过 `AddRuoyuConsulConfiguration` 从 Consul 加载 PostgreSQL 连接信息、OSS 配置等共享参数；`start.sh` 仅传递 Consul 地址和服务标识（数据库名），不再硬编码连接串或凭证。

Student 可部署在独立的局域网宿主机。调用方通过 Consul `config/ruoyu/service-endpoints.json` 中的 `StudentService:Url` 访问其 host 映射端口，不依赖 Docker 容器名解析。

> **HTTP 监听端口固定为 5005**：硬编码在 `Program.cs` 的 `ConfigureKestrel` 中，不通过配置键 `Endpoints:Http` 读取，启动脚本也不再注入 `Endpoints__Http` 环境变量。host 端口映射通过 `start.sh` 的 `Port` 变量控制（`-p ${Port}:5005`）。

启动顺序：
1. 从 `appsettings.json` 读取 Consul 连接参数（Host/Port/Token 等）
2. 从 Consul KV `config/ruoyu/` 前缀加载共享配置
3. 使用 `SharedPostgreSqlConnectionStringFactory` 组装连接串
4. 环境变量优先级高于 Consul（用于临时覆盖）

### Consul 配置节

```json
{
  "Consul": {
    "Host": "192.168.100.10",
    "Port": 8500,
    "ServiceName": "Ruoyu.Study.Student",
    "KvPrefix": "config/ruoyu",
    "TimeoutMs": 3000,
    "RetryCount": 3,
    "EnableCache": true,
    "CacheDirectory": "./data/consul"
  }
}
```

### 从 Consul 获取的共享配置

| 配置键 | 说明 |
|--------|------|
| `PostgreSql:Host` | PostgreSQL 主机地址 |
| `PostgreSql:Port` | PostgreSQL 端口 |
| `PostgreSql:Username` | PostgreSQL 用户名 |
| `PostgreSql:Password` | PostgreSQL 密码 |
| `Oss:InternalEndpoint` | 后端实际连接的 S3/SeaweedFS 地址（`host:port`） |
| `Oss:InternalSecure` | 内部 S3 连接是否使用 HTTPS |
| `Oss:AccessKey` | OSS Access Key |
| `Oss:SecretKey` | OSS Secret Key |
| `Oss:BucketName` | OSS Bucket 名 |
| `Oss:PublicBaseUrl` | OSS 预签名公共基础 URL（当前为 `https://study.example.org/oss`） |

### 服务本地配置

| 配置键 | 说明 | 来源 |
|--------|------|------|
| `Database:Name` | 数据库名（`ruoyu_study_student`） | 环境变量 / appsettings.json |
| `ConnectionStrings:StudentDb` | 连接串兜底（开发环境） | appsettings.json |
| `FingerprintCleanup` | 指纹清理配置 | appsettings.json |
| `Lexarbor:BaseUrl` | Internal Lexarbor base URL, with a five-second request timeout. An empty URL leaves the catalog unavailable. | Consul / 环境变量 / appsettings.json（空默认值） |
| `Lexarbor:SupplementaryBookId` | Lexarbor 补充词书 ID，必须与 Lexarbor 的 `MeaningSubmissions:BookId` 相同；不出现在计划书单中，也不能作为计划范围（ADR-0027）。空 = 不过滤 | Consul / 环境变量（`Lexarbor__SupplementaryBookId`）/ appsettings.json（空默认值） |
| `Lexarbor:ApiKey` / `Lexarbor:Integration:ApiKey` | Scoped keys for catalog and optional notebook calls. See [Lexarbor business API keys](#lexarbor-business-api-keys). | Student deployment secrets |
| `LoginQuoteAi:ApiKey` / `BaseUrl` / `Model` | 登录页激励语的可选 AI 候选生成（OpenAI 兼容；未配置时只能手动添加），见 [Login Quotes](../modules/LoginQuotes.md#configuration)；`start.sh` 默认沿用 `VL_*` | 环境变量（`LoginQuoteAi__*`，由 `LOGIN_QUOTE_AI_*` / `VL_*` 传入） |
| `Doctheca:BaseUrl` | Doctheca 内部 API 基地址（含 PathBase；教材录音，ADR-0021；内网匿名调用，JSON 5 秒、字节等待响应头 40 秒，不带凭据；空/非法 = 未配置，`/api/textbook-audio/*` 返回 503 `TEXTBOOK_AUDIO_UNAVAILABLE`）。需 Doctheca ≥ v0.1.2、内部 S3 配置完整，且公网入口屏蔽 `/internal/*`（内部 API 始终开启，无需开关），见[教材录音](../modules/TextbookAudio.md#deployment-requirements) | Consul / 环境变量（`Doctheca__BaseUrl`）/ appsettings.json（空默认值） |

> HTTP 监听端口固定为 5005，不再通过 `Endpoints:Http` 配置。

### 启动脚本与跨主机地址

| 变量 | 默认值 | 说明 |
|------|--------|------|
| `CONSUL_HTTP_ADDR` | `192.168.100.10:8500` | Consul HTTP API 地址；仓库值是示例内网地址，部署时替换为实际地址 |
| `CONSUL_TOKEN` | （空） | Consul ACL token（启用 ACL 时必需） |
| `Database__Name` | `ruoyu_study_student` | Student 数据库名 |
| `Port` | `5005` | host 端口映射 |

`start.sh` 使用 Docker 默认 bridge 网络，不再创建或加入 `ruoyu-net`，也不再通过 `host.docker.internal` 访问 Consul。部署时必须保证容器能访问 `CONSUL_HTTP_ADDR`、Consul 中的 PostgreSQL 地址和 `Oss:InternalEndpoint`。

调用方使用以下共享配置：

```json
{
  "StudentService": {
    "Url": "http://192.168.100.10:5005"
  }
}
```

仓库地址仅为示例。Consul 初始化脚本使用 `cas=0`，修改 seed JSON 不会覆盖已有实时 KV；迁移时必须同时更新 live KV。Mistake、User Portal API、Teacher Portal API、Admin Portal API 在启动时读取该配置，更新 live KV 后需要逐个重启并检查。

部署后的冒烟检查应在 Student 目标宿主机上通过 host 映射端口访问，默认地址为 `http://127.0.0.1:5005/health`；跨服务业务验证见 [`docs/deploy-test/`](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/deploy-test/README.md)。

### 服务端口

| 端口 | 协议 | 用途 |
|------|------|------|
| 5005（容器内固定） | HTTP | 学生服务唯一端口（gRPC 已下线） |
| host 映射端口 | — | host 访问容器服务的映射端口（`start.sh` 的 `Port` 变量，`-p ${Port}:5005`） |

> 协议策略遵循 [ADR-001](../overview/ADR-001-student-webapi-only.md)：WebAPI-Only，gRPC 端口 5005 已于 2026-07-12 转为 HTTP。

### 指纹清理配置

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

## 健康检查

- `GET /`：返回服务状态字符串。
- `GET /health`：执行包含 PostgreSQL 的健康检查，成功时返回 `Healthy`。
- 跨主机切换后，应从每个调用方宿主机或其 Docker 网络访问 `http://<student-host>:5005/health`。

## 数据库备份与恢复

`RetireMistakeSourceIntegration` 迁移（启动时也以同一 SQL 收敛盖章库）删除已退役的 Mistake 来源集成结构：`upload_source_snapshot`、`source_handoff_receipt`、`returned_record_operation`、`upload_record_removal_tombstone` 四张表及其守卫函数/触发器，以及只服务游标扫描的 `processing_entered_at` 列、触发器和 `IX_image_upload_record_status_created_at_id` 索引。任一退役表仍有行时迁移在同一事务内报错（错误信息给出表名），不删除任何结构；此时先归档并清空该表再升级。发布前照常备份。Down 只重建空结构，不恢复已删除的数据。

```bash
# 备份
docker exec ruoyu-postgres pg_dump -U postgres ruoyu_study_student | gzip > backup_student_$(date +%Y%m%d_%H%M%S).sql.gz

# 恢复
gunzip -c backup_student_20240101_020000.sql.gz | docker exec -i ruoyu-postgres psql -U postgres -d ruoyu_study_student
```

## 常见问题排查

### 文件上传失败

1. 检查 Consul 中的 `Oss:InternalEndpoint`、`InternalSecure`、AccessKey 和 SecretKey。
2. 从 Student 容器所在宿主机验证实际 SeaweedFS 地址可达。
3. 在 SeaweedFS 所在宿主机检查服务状态和磁盘空间。

## Mistake 本地服务认证部署

wire 合同、启动配置键与失败关闭见 [服务身份](../Integration/Mistake/ServiceIdentity.md)。`start.sh` 可选读取 `STUDENT_SERVICE_AUTH_ENV_FILE`（部署者文件，0600）与 `STUDENT_SERVICE_AUTH_PUBLIC_KEYS_DIR`（绝对目录），将公钥目录只读挂到 `/run/ruoyu/mistake-public-keys`，env 只填写路径与公共 trust 参数。两个参数需同时提供，脚本在停止原容器前验证其存在。示例文件内容：

```dotenv
Student__Integration__Mistake__PublicKeys__0__KeyId=mistake-v1
Student__Integration__Mistake__PublicKeys__0__PublicKeyPath=/run/ruoyu/mistake-public-keys/mistake-v1.pem
```

部署目录 0700，env/密钥文件 0600；Student 不接收私钥。该身份现在只用于 Emenda 持有共享原图（`originals.hold`），相关路由始终认证；没有公钥 ring 时它们返回 401。旧的 `RequireAuthentication`、`SourceSnapshots:Enabled`、`SourceHandoffsEnabled` 键已不再读取，可从部署配置中删除。普通健康检查不证明认证可用。

轮换先向 ring 添加新 kid 公钥并重启 Student，再切换 Mistake signer kid/private 并重启；等待至少 65 秒（60 秒 TTL+5 秒 skew）后撤旧公钥并重启 Student。提前撤旧会拒绝旧 JWT；恢复仍许可的旧公钥并重启可回退，Student 不从 token URL 获取钥匙。

公钥挂载的隔离验证见 [部署验证](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/tests/deployment/README.md)。

## PostgreSQL 专项测试

启动串行锁覆盖 schema 发现/盖章/收敛，部署须评估等待并预先备份。专项连接必须为自有 PG15 admin：`STUDENT_SCAN_TEST_CONNECTION`。fixture 创建/删除随机库，不试写共享业务库。

## Legacy listening calendar compatibility

The Student-only update adds [AddLegacyListeningCalendar](../../src/Database/Migrations/20261028000000_AddLegacyListeningCalendar.cs); Portal and browser contracts stay compatible. Stop all Student writers during the schema change, back up the complete database and verify restoration into an isolated database before switching. Let the upgraded Student run the migration/startup convergence, then verify the mirror trigger, unique source reference, backfilled post-activation count/totals and unchanged original sessions, native passes and activation instant. Resume traffic and confirm an old-interface report contributes once to the same student/teacher calendar. Existing qualifying records are included without requiring replay or browser refresh.

Legacy compatibility retains elapsed time and the original visit/session effectiveness; it cannot reconstruct speed, individual loops or coverage. See [ListeningCalendar](../modules/ListeningCalendar.md#storage-and-migration). Keep the compatibility schema and code when repairing an upgrade. Down refuses if compatibility rows exist; use a forward fix or a verified full restore with writers stopped and post-backup learning accounted for. Do not delete learning records to force downgrade. Verify locally with the Student Release build/tests and a dedicated PostgreSQL connection; the focused suite is `TextbookListeningPostgresTests` (including `LegacyListeningCalendarPostgresTests.cs`).

## Lexarbor business API keys

Use Lexarbor v0.2.0-rc.5 or a compatible version. Student forwards learner requests under `/learning/v1/api/vocabulary` and preserves the Portal HTTP contract. Student owns student identity, first-access provisioning and the durable deletion outbox.

Single-unit practice requires a Lexarbor build containing [the unit practice endpoints](https://github.com/philfanzhou/Lexarbor/blob/560d1329f1a6d78bbe68166da0e936493b321a78/src/Lexarbor.Service/Learning/UnitPracticeEndpoints.cs). The v0.2.0-rc.5 tag predates those routes. The choice and mixed question modes also require [Lexarbor PR #440](https://github.com/philfanzhou/Lexarbor/pull/440), merged as `59c954fd`, which migrates Lexarbor's learner schema to version 4. Upgrade Lexarbor before the User Portal: an older Lexarbor ignores the mode and starts a spelling session, which the portal rejects as an unexpected response. Student forwards the new request fields unchanged. Lexarbor's learning service also needs its own catalog origin and catalog-scoped key to create the practice snapshot. Saving a missed word uses Lexarbor's existing meaning-submissions key (`Lexarbor:Integration:ApiKey`) to resolve the word and meaning. A successful book lookup through Student only verifies Student's catalog configuration. The [live mobile integration check](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/tests/integration/docs/README.md#single-unit-practice) exercises both reads, grading and correction.

For the unit practice book picker, deploy Lexarbor with `GET /api/vocabulary-books/unit-practice` first, then Student and the User Portal.

Counting unit practice and extra review words toward the daily check-in requires a Lexarbor build with learner storage version 10 ([daily word count storage](https://github.com/philfanzhou/Lexarbor/blob/main/docs/development/Deployment.md#daily-word-count-storage)). Student forwards the new `dailyWords` field unchanged and needs no deployment. Upgrade Lexarbor before the User Portal; the portal falls back to the group counts when the field is absent.

| Student setting | Purpose |
|---|---|
| `Lexarbor:BaseUrl` | Internal HTTPS Lexarbor origin. An explicitly configured trusted HTTP test origin requires `Lexarbor:AllowInsecureHttp=true`. |
| `Lexarbor:Learning:ApiKey` | Server-side key with the learning scope for a stable caller. |
| `Lexarbor:Learning:StoreId` | On a new installation, pin the UUID from authenticated `GET /learning/v1/storage` for a fresh caller store. A migrated installation uses its saved store and generation. |
| `Lexarbor:ApiKey` and `Lexarbor:SupplementaryBookId` | Catalog key and supplementary-book filter for book and unit browsing. |
| `Lexarbor:Integration:ApiKey` | Meaning-submissions key for manual notebook search. |

Keep keys in the Student secret environment file. Lexarbor manages FSRS, grading, question generation, notebook submissions and photo recognition, including its own provider credentials. After changing Student settings, verify the student and teacher Portal views and use a synthetic learner for write and retry checks.

An unbound installation returns 503 for learning. An installation with old learning tables must first complete the [verified handoff and table retirement](LearningHandoff.md) on Student `7ae1659d`. Startup preserves any remaining local history and stops with the upgrade instruction.

## Pool budget in the launch script

Export `Database__Pool__MaximumSize`, `Database__Pool__MinimumSize` and
`Database__ApplicationName` per service before calling `start.sh`.
For example, a maximum of 6 and minimum of 0 allow one pooled data source per
replica to use up to six physical sessions. Include all replicas and rollout
overlap in the server budget. The script accepts positive maxima and nonnegative
minima in decimal without leading zeros (up to nine digits). Set both together.
Confirm pooling is enabled and inspect the effective settings at startup and in
`pg_stat_activity`. Unset these variables and recreate the container with its
previous configuration to roll back.

The script also passes through the optional `Database__Pool__IdleLifetimeSeconds`
and `Database__Pool__PruningIntervalSeconds`. Use positive decimal integers up
to nine digits. Configure them together, for example 60 and 5. The idle lifetime
must cover the pruning interval. Verify session counts and connection checkout
latency after a burst. Restore the previous settings to roll back.

## Optional download concurrency

When large downloads contend with interactive writes on a shared storage node,
set `Oss__DownloadConcurrency` to a positive integer from 1 to 9999 before
running `start.sh`. This sets `Oss:DownloadConcurrency`. Omit the setting
to keep the previous unlimited behavior.

The per-instance limit applies to S3 reads through the streaming reader, including learner image downloads and the streamed copy fallback. The slot covers the stream consumer. A consumer must finish before starting another read on this instance.
Waiting callers can cancel. Budget all replicas together. A lower limit can
increase download latency. Compare download throughput and P95 with edit
and CRUD P95 under concurrent load before retaining a value. To roll back,
remove the setting and restart the service.

## Image storage cutover

Existing installations keep the shared bucket and legacy fingerprint lookup across
`uploads/`, `mistakes/` and `homework/` by default. The signing API accepts
only safe Studia image keys under `uploads/` and `homework/`. Shared originals
under `uploads/originals/` still require the protected API. Startup no longer
purges old thumbnails.

1. Drain writers and restart every instance with `Oss__MaintenanceMode=true`
   (default false). All routes including health return 503. Application workers and
   database initialization do not run. Check for other writers and outstanding signed URLs.
2. Inventory historical foreign fingerprints before splitting. Resolve any remaining
   `mistakes/` references with Emenda. Provision the target, copy files with their
   original keys and verify the full inventory including private originals and thumbnails.
3. Set `Oss__BucketName` and `Oss__DedicatedBucket=true` only after verification.
   Dedicated mode never creates a missing bucket. It limits writes to `uploads/`,
   checks exact owned fingerprint keys and retains foreign rows without probing them.
   A confirmed missing key in an existing bucket can still cause fingerprint deletion.
   An empty or incomplete target must never go live.
4. Clear maintenance mode and restart. Test protected original reads, legacy links,
   duplicate detection and new uploads. On rollback fence writers again, reconcile
   new writes and restore the prior bucket and mode together.

The S3 identity needs bucket existence checks as well as object metadata access.
Network, permission and bucket failures do not prove an object is missing. Uncertain
synthetic fingerprint reads are retried in a later pass.

## Owner-published orientation

Enable only after deploying StructaDoc v2 on the private network. Set
`Orientation__Enabled=true`, `Orientation__Endpoint` (StructaDoc origin),
`Orientation__ApiKey` (dedicated image:orient grant) and
`Orientation__S3Origin` (same trusted path-style S3 origin as StructaDoc).
Supply credentials through protected configuration. Never log the grant or signed URLs.

The feature is off by default. Existing rows stay unqueued. Newly admitted originals
are processed from the current content digest with an independent operation and
attempt. Auto may return unchanged upright/uncertain JSON or verified normalized
and/or rotated JPEG/PNG bytes. Explicit clockwise corrections are bound to the
same source revision. Staged files are read back before a single guarded publication.
A stale lease or changed source cannot publish. A crash leaves the old file current
or the new file committed. Retired files remain eligible for delayed cleanup.

Defaults under Orientation are Concurrency 2, HttpSeconds 40, WriteSeconds 30,
LeaseSeconds 90 and SignatureSeconds 120. HTTP 429 honors Retry-After with jitter.
Transient attempts back off for 5, 15, 30, 60 and 300 seconds then 15 minutes.
Invalid media stops. Five consecutive service failures or an authorization error
pause the instance. A 30-second health probe permits a single real call before
recovering affected service retries. Monitor queue age (5/30 minutes), saturation
(over 20% in five minutes, minimum 20 calls), outages (2/10 minutes) and cleanup
overdue by 24 hours. Disable intake and drain before rolling back to old readers.
Retain the additive schema, current image objects and protected database backup.
