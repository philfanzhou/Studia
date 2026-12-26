# 功能索引

- [Student tutoring](./Tutoring.md) covers conversations, answer generation and authorized analysis.

- [Learning analysis archive](./AnalysisArchive.md) covers scoped imports, version retrieval and materials.

| 业务域 | 功能点入口 |
|--------|------------|
| ImageUpload | [FingerprintCleanup](./ImageUpload/FingerprintCleanup/01-FEATURE.md), [ImageFingerprint](./ImageUpload/ImageFingerprint/01-FEATURE.md), [ImageRotation](./ImageUpload/ImageRotation.md), [ImageUploadSubmit](./ImageUpload/ImageUploadSubmit.md), [UploadRecordRevision](./ImageUpload/UploadRecordRevision.md) |
| OssManagement | [OssObjectDelete](./OssManagement/OssObjectDelete/01-FEATURE.md), [OssObjectList](./OssManagement/OssObjectList/01-FEATURE.md), [OssObjectMove](./OssManagement/OssObjectMove/01-FEATURE.md), [OssPathQuery](./OssManagement/OssPathQuery/01-FEATURE.md) |
| StudentOpenSubject | [AvailableSubjectList](./StudentOpenSubject/AvailableSubjectList/01-FEATURE.md), [OpenSubjectQuery](./StudentOpenSubject/OpenSubjectQuery/01-FEATURE.md), [OpenSubjectSet](./StudentOpenSubject/OpenSubjectSet/01-FEATURE.md) |
| StudentProfile | [StudentCreate](./StudentProfile/StudentCreate/01-FEATURE.md), [StudentQuery](./StudentProfile/StudentQuery/01-FEATURE.md), [StudentUpdate](./StudentProfile/StudentUpdate/01-FEATURE.md) |
| StudentUserMapping | [UserStudentLink](./StudentUserMapping/UserStudentLink/01-FEATURE.md) |
| VocabularyLearning | [VocabularyLearning](./VocabularyLearning/README.md) — 记忆卡存储与 FSRS-6 调度核心（无 HTTP，供每日学习与统计任务调用）; [VocabularyPlan](./VocabularyLearning/VocabularyPlan.md) — 词汇学习计划与 Lexarbor 词库客户端（`/api/vocabulary` 计划组，IKKT4U）; [FreeReview](./VocabularyLearning/FreeReview.md)、[DailyLearning](./VocabularyLearning/DailyLearning.md) — 每日新词与复习编排、出题与判分（`/api/vocabulary` 学习组，IKKT4V）; [Overview](./VocabularyLearning/Overview.md) — 只读词汇量/记忆阶段/到期卡/当前计划概览; [PlanStats](./VocabularyLearning/PlanStats.md) — 只读批量计划进度/打卡率; [WordList](./VocabularyLearning/WordList.md) — read-only mastered-word and due-review lists |
| ImageClassification | ImageClassificationWorker — 简单分类器，将所有图片标记为 "mistake"，设置状态为 Processing，等待 Mistake 轮询 |
| LoginQuotes | [Login Quotes](./LoginQuotes.md) — the student sign-in page's rotation pool of motivational lines and AI candidates |
| ListeningCalendar | [Listening calendar](./ListeningCalendar.md) — per-pass content time, daily check-ins and effective details |
| TextbookAudio | [TextbookAudio](./TextbookAudio.md) — read-only Doctheca catalog, playback links and byte relay, independent of vocabulary plans |
