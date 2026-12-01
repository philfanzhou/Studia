# Oss

本功能块描述 `ruoyu.student` 与 OSS / SeaweedFS 之间的交互点。

当前功能点：

- [OssImageStorage](./OssImageStorage/01-FEATURE.md)
- [Homework 图片转正](./HomeworkImagePromotion.md)

边界说明：

- `student -> OSS`：通过 `IOssService` 管理学生上传图片的存取、删除和迁移
- OSS 是基础设施，不是业务主数据源
