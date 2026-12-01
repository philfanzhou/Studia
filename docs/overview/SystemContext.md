# ruoyu.student 系统上下文

## 服务定位

`ruoyu.student` 是学生域后端服务，负责承载学生主数据、学生与 Identity 账户映射、开放学科、图片上传记录、图片指纹，以及与图片分析链路相关的学生侧数据。

它不是前端，也不是错题服务本身，而是学生域数据与上传生命周期的主责服务。

## 当前系统位置

```text
Portals  ──────► Student ──► PostgreSQL
Emenda   ──────►    │
Homework ──────►    └──────► SeaweedFS
```

## 上游调用方

### user_portal

- 通过 Student HTTP API 查询当前 Identity 账户关联的学生列表
- 通过 Student HTTP API 创建图片上传记录、查询上传记录、触发学生侧上传链路
- 典型用途：
  - 登录后获取可切换学生
  - 学生上传图片
  - 学生查看和管理自己的上传记录

### teacher_portal

- 通过 Student HTTP API 获取教师可操作学生上下文
- 通过 Student HTTP API 获取与错题处理相关的学生侧上传信息
- 典型用途：
  - 登录后确定当前教师可见的学生
  - 错题审核链路中回看上传来源

### user_portal 管理端（Portal 管理端，ADR-0030）

- 原由已停用的 Ruoyu.Admin 发起的管理调用，现由 User Portal 管理端（`/console/`）发出
- 通过管理端接口维护学生档案、Identity 账户绑定、开放学科与上传记录
- 典型用途：
  - 创建和维护学生资料
  - 查看上传记录
  - 管理开放学科

### Emenda

Emenda polls classified Student uploads and reports processed image paths using the service identity in [ADR-0014](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0014-mistake-student-local-service-identity.md). Emenda owns the mistake items and visual analysis. See the [Student integration contract](../Integration/Mistake/README.md).

### Homework

Homework calls Student for assignment image cleanup.

## Storage

### OSS / SeaweedFS

Student stores uploaded images and serves access to them through the Student API.

### PostgreSQL

- `ruoyu.student` 的主数据落在本服务数据库中
- 主要包括：
  - 学生档案
  - Identity 账户映射
  - 开放学科
  - 上传记录
  - 图片指纹

## 与 Identity 的关系

`ruoyu.student` 逻辑上依赖 `SignaCore` 的账户标识，但它不是 Identity 的替代品。

- Identity 主责：
  - 用户账户
  - 登录态
  - 用户名、密码、认证信息
- student 主责：
  - 记录"哪个 Identity 账户对应哪个学生"
  - 提供学生上下文切换与学生侧主数据

注意：

- `ruoyu.student` 存的是 `identity_account_id`
- 用户名、认证、会话不归 `ruoyu.student` 持有
- 账户真实性通常由上游 portal 或 Identity 服务本身保证

## 设计边界

### 本服务负责

- 学生主数据
- 学生与 Identity 账户映射
- 开放学科
- 学生上传记录生命周期
- 上传图片指纹去重
- 学生侧图片分析触发

### 本服务不负责

- 用户认证与登录
- 错题业务主数据
- 错题审核状态
- Portal 页面与 BFF 展示逻辑
- OSS 基础设施实现细节
- VL 模型平台本身

## 阅读顺序

- 看协议边界： [Integration.md](./Integration.md)
- 看关键时序： [KeyFlows.md](./KeyFlows.md)
- 看数据归属： [DataOwnership.md](./DataOwnership.md)
