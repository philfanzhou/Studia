# ruoyu.student 集成关系

## 总览

本文件只描述 `ruoyu.student` 与其他服务或外部依赖之间的边界，不描述服务内部实现细节。

如果要按"功能块 / 功能点"的方式查看这些交互，请继续阅读：

- [Integration/README.md](../Integration/README.md)
- [Integration/Mistake/README.md](../Integration/Mistake/README.md)
- [Integration/Homework/README.md](../Integration/Homework/README.md)
- [Integration/Portals/README.md](../Integration/Portals/README.md)
- [Integration/Identity/README.md](../Integration/Identity/README.md)
- [Integration/Oss/README.md](../Integration/Oss/README.md)

## 依赖矩阵

| 对象 | 方向 | 协议/方式 | `ruoyu.student` 承担的职责 | 关键注意点 |
|------|------|-----------|----------------------------|------------|
| `user_portal` | 上游 -> student | HTTP | 提供学生列表、默认学生、上传记录与图片上传能力；提供图片暂存（StageImage）和预签名 URL（GetPresignedUrl）；登录页激励语（见下）；管理端（`/console/`，ADR-0030）经 `ConsoleStudentClient` 调用学生档案、Account Mapping、开放学科与上传记录管理接口 | portal 负责用户会话，student 不负责登录 |
| `teacher_portal` | 上游 -> student | HTTP | 提供教师链路中需要的学生上下文与上传侧数据；提供预签名 URL（GetPresignedUrl） | teacher 侧展示与审核不归 student |
| `SignaCore` | 逻辑依赖 | 账户 ID 引用 | student 保存和使用 identity_account_id | student 不拥有用户认证数据 |
| Emenda | Caller → Student | HTTP and ADR-0014 RS256 service identity | Student publishes Processing uploads and removes processed image paths when Emenda reports completion. | Emenda owns mistake items. See the [integration contract](../Integration/Mistake/README.md). |
| Homework | Caller → Student | HTTP | Student handles assignment image cleanup. | Homework owns assignments and submissions. |
| OSS / SeaweedFS | Student → storage | `IOssService` | Student stores and reads uploaded images. | Student owns upload records and image fingerprints. |
| `user_portal` | 上游 -> student | HTTP | 登录页激励语：匿名随机读取一句启用的激励语，管理端增删、启停与 AI 候选（[Login Quotes](../modules/LoginQuotes.md)） | 这些内部路由与 Student 其他管理路由一样在内网匿名；`generate` 会消耗 AI 额度 |
| OpenAI 兼容 AI 服务 | student -> 下游 | HTTP | 生成登录页激励语候选（可选 `LoginQuoteAi`） | 未配置时只能手动添加；单次最长约 25 秒 |
| StructaDoc（外部仓库） | student -> 下游 | HTTP + scoped API key | 生词本拍照导入的非归档图片文字识别 `POST /api/v1/image/recognize`（[Notebook](../modules/VocabularyLearning/Notebook.md#photo-import)，默认关闭） | 照片只在请求内传递、双方都不存档；不可用时拍照导入返回 503，手动加词不受影响 |
| Lexarbor | Student → Lexarbor | HTTP with the catalog API key | Batch exact lookup for notebook photo previews | Student sends extracted spellings. See the [Notebook contract](../modules/VocabularyLearning/Notebook.md#photo-import). |
| PostgreSQL | student -> 下游 | EF Core / SQL | 保存本服务主数据 | 不应把 mistake 主数据混入 student 库 |

## HTTP integration boundaries

### 1. Student management through the User Portal console

典型能力：

- 创建学生
- 更新学生
- 查询学生
- 管理 Identity 账户绑定
- 管理默认学生
- 管理开放学科

边界：

- Portal 负责把当前登录账户上下文转换成业务操作
- `student` 只处理学生域数据，不处理浏览器登录态
- 本服务仅供 Portal 管理端（User Portal 管理端，ADR-0030；原消费方 Ruoyu.Admin 已停用）调用，不面向终端用户

### 2. Portal upload and learning APIs

典型能力：

- 上传图片路径
- 查询上传记录
- 管理上传记录状态
- 移除上传记录中的图片
- **StageImage**：BFF 层图片暂存上传（替代 BFF 直接操作 OSS）
- **GetPresignedUrl**：生成预签名 URL（替代 BFF 直接下载图片）；支持缩略图生成（当 `size` 参数不为空且不为 `full` 时触发）
  - 尺寸映射：`full`=原图, `medium`=800px, `small`=400px, `thumbnail`=200px
  - 缩放模式：`ResizeMode.Max`（保持宽高比，长边不超过指定像素）
  - 缩略图与原图同目录，路径格式 `{dirname}/{stem}_{size}.jpg`（示例：原图 `uploads/2025/06/14/abc/image.jpg` → 缩略图 `uploads/2025/06/14/abc/image_small.jpg`）
  - 缓存命中：直接返回预签名 URL
  - 缓存未命中：下载原图 → Common GuardedImageDecoder 缩放 → 上传到 OSS → 返回预签名 URL
  - 降级策略：缩略图生成失败时返回原图 URL + Warning 日志
  - 路径前缀校验：仅允许 `uploads/` 和 `mistakes/`

边界：

- Portal 负责文件接入、页面展示和用户交互
- `student` 负责学生侧图片容器、状态和去重
- `student` 作为 OSS 代理，BFF 层不持有 OSS 凭证

### 3. Emenda polling

Emenda reads Processing uploads over HTTP and analyzes and copies their mistake images. Student updates or removes the original upload record after Emenda reports the processed paths. Emenda persists review decisions in its own database. See [the Student integration contract](../Integration/Mistake/README.md).

### 4. Homework image cleanup

Homework calls Student to remove teacher assignment images. See the [Homework integration](../Integration/Homework/README.md).

### 5. Identity 账户映射（逻辑依赖）

典型能力：

- `GetStudentsByIdentityAccountId`
- `GetIdentityAccountsByStudentId`
- `LinkIdentityAccountToStudent`
- `UnlinkIdentityAccountFromStudent`
- `SetDefaultStudent`

职责分工：

- `student` 持有 `identity_account_id` 与学生的映射关系
- `student` 不调用 Identity API，不持有认证数据
- 账户真实性由上游 portal 或 Identity 保证

## 一致性要求

### 上传记录与错题条目

- `student` 负责上传记录与图片容器
- Emenda owns mistake items.
- 两边通过 `source_upload_id` 和图片路径关联，不做跨库双写

### Identity 账户与学生关系

- 账户信息主数据归 Identity
- 账户与学生的映射关系归 `student`
- 用户名、密码、认证状态不能从 `student` 反推为主数据

### OSS 文件与业务记录

- OSS 只保存对象
- 上传记录、图片指纹、删除语义归 `student`
- 清 OSS 文件不能替代清业务记录，反之亦然

## 失败语义

| 场景 | 推荐语义 |
|------|----------|
| A Portal sends invalid input to Student | HTTP 400 |
| Emenda reports a previously completed image removal | Student uses the removal tombstone to confirm the replay. |
| OSS 删除失败 | 业务记录与指纹清理需有补偿策略，避免悬挂文件 |

## 兼容性要求

- Portal and Emenda upgrades must preserve the Student HTTP contract.
- 学生域 ID、上传记录 ID、Identity 账户 ID 的语义不能在不同服务中各自重定义
