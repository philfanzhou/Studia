# ruoyu.student 跨服务数据归属

Studia owns [analysis reports and revisions](../modules/AnalysisArchive.md), including their materials. Evidence links leave the original learning records with their source systems.

Studia stores the [exercise homework link](../modules/AnalysisArchive.md#exercise-homework). Exercita owns the assignment, submissions and reviews. The PDF remains in the original Studia revision.

## 目的

本文件回答一个问题：哪些数据归 `ruoyu.student` 主责，哪些只是引用，哪些明确归别的服务。

不把这层写清楚，后续最容易出现：

- 双写
- 越权更新
- 删除链路不一致
- portal 把 BFF 缓存误当主数据

## 主责矩阵

| 数据对象 | 主责服务 | 其他服务可否持有副本 | 说明 |
|----------|----------|----------------------|------|
| 学生档案 `student_profile` | `ruoyu.student` | 可读，不应自行持久化为真相源 | 学生姓名、年级、创建更新时间等归 student |
| 学生-Identity 映射 `student_user_mapping` | `ruoyu.student` | 可缓存，不应双写 | 账户和学生的绑定关系归 student |
| 默认学生 / 开放学科 | `ruoyu.student` | portal 可读取展示 | 学生域配置，不归 portal |
| 上传记录 `image_upload_record` | `ruoyu.student` | portal 可显示，mistake 可引用 | 上传记录是 student 的图片容器 |
| 图片指纹 `image_fingerprint` | `ruoyu.student` | 不建议外部持久化 | 去重和清理语义归 student |
| 错题条目 `mistake_item` | Emenda（外部仓库，ADR-0031） | student 只引用 `source_upload_id` 关系 | 错题主数据不归 student |
| 错题审核状态 | Emenda（外部仓库） | portal 可展示 | 审核流转不归 student |
| Identity 账户信息 | `SignaCore` | student 仅存账户 ID | 用户名、密码、认证状态不归 student |
| OSS 对象文件 | OSS / SeaweedFS | student 维护引用关系 | 文件不是业务真相，引用关系才是 |

## student 允许持有的引用

### 1. IdentityAccountId

允许：

- 在 student 数据库中保存 Identity 账户 ID
- 用它表达"哪个账户可操作哪个学生"

不允许：

- 把用户名、密码、认证状态当作 student 主数据
- 在 student 内重建一套用户账户系统

### 2. source_upload_id

允许：

- `mistake_item` 引用学生上传记录的来源 ID

不允许：

- `student` 反向持有完整错题主数据副本
- 两边分别维护审核状态

### 3. image_paths

允许：

- `student` 管理上传记录中的图片路径
- `mistake` 在提交与审核时临时使用这些路径

不允许：

- `mistake` 擅自把上传记录当成自己的持久化图片容器
- portal 直接把 OSS 路径当成主业务记录来源

## 删除边界

### student 删除上传记录时

应删除：

- `image_upload_record`
- `image_fingerprint`
- 关联 OSS 文件

不应直接删除：

- `mistake_item`
- Identity 账户

### mistake 审核完成时

可触发：

- 通知 `student` 移除上传记录中的已消费图片

不应直接做：

- 直接修改 `student` 数据库
- 直接把 `image_upload_record` 当成 mistake 自己的表处理

## 双写禁区

以下行为应视为禁区：

- portal 自己维护一份学生真相表
- portal 自己维护上传记录真相表
- `student` 自己维护错题审核状态
- `mistake` 自己维护上传记录剩余图片列表
- 任意服务把 OSS 文件是否存在当成唯一业务真相

## 建议的引用规则

- 真相源只保留一份
- 其他服务只保留：
  - 主键
  - 必要展示字段
  - 可丢弃缓存
- 需要改数据时，只能调主责服务的契约

## 与当前文档的关系

- 表结构细节见 [database/](../database/README.md)
- 集成边界见 [Integration.md](./Integration.md)
- 时序链路见 [KeyFlows.md](./KeyFlows.md)
