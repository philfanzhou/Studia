# TeacherPortalUploadAccess — 设计说明

## 目录位置

```text
src/services/ruoyu.student/docs/Integration/Portals/TeacherPortalUploadAccess/
├── 01-FEATURE.md
├── 02-SPEC.md
├── 03-DESIGN.md
├── 04-TASKS.md
├── 05-TESTS.md
└── 06-CONVENTIONS.md
```

## 交互双方

- 调用方：`teacher_portal`
- 被调用方：`ruoyu.student`
- 协议：gRPC（StudentLearningGrpcService）
- 场景：错题审核链路

## 推荐实现边界

- `teacher_portal` 负责审核流程和教师交互
- `ruoyu.student` 负责上传记录的查询和状态管理
- 错题审核主状态归 mistake 服务

## 数据流

1. 教师在审核页面查看学生上传记录列表
2. portal 调用 `GetUploadRecords(student_id, status, page, page_size)`
3. 教师点击查看详情，portal 调用 `GetUploadRecord(record_id, student_id)`
4. 审核完成后，portal 调用 `DeleteUploadRecordAfterReview(record_id, student_id)`

## 错误处理

- 无效 record_id 格式：返回 `InvalidArgument`
- 记录不存在：返回 `NotFound`
- student_id 不匹配：返回 `NotFound`（防止越权）
- 退回/删除失败：返回 `success = false`

## 边界决策

- student 不处理审核业务逻辑
- 退回操作只更新状态，不触发其他服务调用
- 审核后删除是 student 侧的记录清理，不影响 mistake 侧数据
