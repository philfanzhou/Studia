# 集成索引

> **Mistake 消费方（[ADR-0031](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0031-retire-mistake-to-emenda.md)）**：Mistake 服务已迁出为外部仓库 [Emenda](https://github.com/philfanzhou/Emenda)；下表 Mistake 行描述的交互由 Emenda 承接。Emenda #23 起不再轮询采集；Student 的扫描、移除、退回回执、来源快照与交接接口已删除，ADR-0014 服务身份只保留共享原图的 `originals.hold`。历史文档保持原文。

| 外部系统 | 交互点入口 |
|----------|------------|
| Lexarbor / 学生词汇复习 | [DailyLearning](../modules/VocabularyLearning/DailyLearning.md)、[FreeReview](../modules/VocabularyLearning/FreeReview.md)（内部匿名词库调用，Portal身份注入边界） |
| Doctheca / 教材录音 | [TextbookAudio](../modules/TextbookAudio.md)（内部匿名只读 API 与限时代理字节转发，ADR-0021） |
| Homework | [Assignment and submission images](./Homework/README.md) |
| Identity | [IdentityAccountBinding](./Identity/IdentityAccountBinding/01-FEATURE.md), [IdentityContextResolution](./Identity/IdentityContextResolution/01-FEATURE.md) |
| Mistake | [集成概览](./Mistake/README.md), [服务身份](./Mistake/ServiceIdentity.md), [DeleteUploadRecordAfterReview](./Mistake/DeleteUploadRecordAfterReview/01-FEATURE.md), [RemoveImagesFromRecord](./Mistake/RemoveImagesFromRecord/01-FEATURE.md), [SubmitMistakeUpload](./Mistake/SubmitMistakeUpload/01-FEATURE.md) |
| Oss | [OssImageStorage](./Oss/OssImageStorage/01-FEATURE.md) |
| Portals | [TeacherPortalStudentContext](./Portals/TeacherPortalStudentContext/01-FEATURE.md), [TeacherPortalUploadAccess](./Portals/TeacherPortalUploadAccess/01-FEATURE.md), [UserPortalImageUpload](./Portals/UserPortalImageUpload/01-FEATURE.md), [UserPortalStudentContext](./Portals/UserPortalStudentContext/01-FEATURE.md) |
