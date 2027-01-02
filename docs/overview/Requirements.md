# ruoyu.student — 服务范围级需求

> 本文档描述 `ruoyu.student` 的服务范围和核心需求边界。
> 详细功能需求已下沉到 [modules/](../modules/) 各功能点文档中。
> 跨服务边界见 [Integration.md](./Integration.md)。

## 1. 服务定位

`ruoyu.student` 是 Ruoyu.Study 教育平台的后端微服务，提供学生档案管理和图片上传分析功能。

## 2. 当前范围

### 2.1 学生档案管理

- 创建、查询、更新学生档案

详细需求：[StudentCreate](../modules/StudentProfile/StudentCreate/01-FEATURE.md) | [StudentQuery](../modules/StudentProfile/StudentQuery/01-FEATURE.md) | [StudentUpdate](../modules/StudentProfile/StudentUpdate/01-FEATURE.md)

### 2.2 学生与 Identity 账户映射

- 学生与 Identity 账户的多对多关联
- 默认学生设置
- 关联/解关联操作

详细需求：[UserStudentLink](../modules/StudentUserMapping/UserStudentLink/01-FEATURE.md)

### 2.3 学生开放学科

- 查询可用学科列表
- 设置学生开放学科及有效期
- 查询学生开放学科

详细需求：[AvailableSubjectList](../modules/StudentOpenSubject/AvailableSubjectList/01-FEATURE.md) | [OpenSubjectSet](../modules/StudentOpenSubject/OpenSubjectSet/01-FEATURE.md) | [OpenSubjectQuery](../modules/StudentOpenSubject/OpenSubjectQuery/01-FEATURE.md)

### 2.4 图片上传与分析

- 图片上传记录管理
- 图片指纹与去重
- Automatic orientation on upload and read compatibility for historical records
- 指纹定期清理

详细需求：[ImageUploadSubmit](../modules/ImageUpload/ImageUploadSubmit.md) | [UploadRecordRevision](../modules/ImageUpload/UploadRecordRevision.md) | [ImageFingerprint](../modules/ImageUpload/ImageFingerprint/01-FEATURE.md) | [ImageRotation](../modules/ImageUpload/ImageRotation.md) | [FingerprintCleanup](../modules/ImageUpload/FingerprintCleanup/01-FEATURE.md)

### 2.5 OSS 对象管理

- OSS 对象列表、移动、删除
- 已注册路径查询（僵尸文件检测）

详细需求：[OssObjectList](../modules/OssManagement/OssObjectList/01-FEATURE.md) | [OssObjectMove](../modules/OssManagement/OssObjectMove/01-FEATURE.md) | [OssObjectDelete](../modules/OssManagement/OssObjectDelete/01-FEATURE.md) | [OssPathQuery](../modules/OssManagement/OssPathQuery/01-FEATURE.md)

## 3. 已移除的范围

以下功能已从当前服务范围中移除，不再作为待补能力规划：

| 功能 | 移除时间 | 原因 |
|------|----------|------|
| 每日打卡 / CheckIn | 2026-06-08 | 不属于当前产品范围，相关数据库表已删除 |
| 学习统计 | 2026-06-08 | 依赖打卡功能，随打卡一起移除 |
| WinForm 桌面管理工具 | 2026-06-08 | 不属于当前产品范围，管理功能由 Ruoyu.Admin 承担 |
| 学生等级计算 / LevelCalculation | 2026-06-11 | 不属于当前产品范围，Level 枚举及 CalculateLevel 方法已移除 |

## 4. 外部依赖

| 依赖方 | 关系 | 说明 |
|--------|------|------|
| SignaCore | 逻辑依赖 | student 持有 identity_account_id 引用，不调用 Identity API |
| user_portal / teacher_portal（含管理端，ADR-0030） | 上游调用方 | 通过 gRPC 调用 student 服务 |
| ruoyu.mistake | 双向交互 | student 提交错题，mistake 回调清理图片 |
| Exercita | Caller | Asks Student to clean up removed teacher assignment images. |
| OSS / SeaweedFS | 基础设施 | 图片存储 |
| VL Provider | 外部 AI 服务 | 图片分析 |

详细集成边界见 [Integration.md](./Integration.md)

## 5. 非功能需求

- gRPC 响应时间：简单查询 P95 < 100ms
- 数据库查询使用适当索引
- 提供健康检查端点
- 所有接口进行输入验证
- 错误使用正确的 gRPC 状态码（InvalidArgument, NotFound）

## 6. 数据完整性

- 学生必须至少关联一个 Identity 账户
- 一个账户可关联多个学生（多对多）
- 上传记录是纯图片容器，不携带学科/年级分类
- 一次上传建议不超过 9 张图片（VL 分析能力边界，服务端不做硬性数量限制）
- 图片路径清空时自动删除整条记录

数据库事实源：[database/](../database/README.md)
