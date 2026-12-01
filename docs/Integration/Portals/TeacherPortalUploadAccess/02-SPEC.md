# TeacherPortalUploadAccess — 详细需求规格

## 功能概述

本功能点定义 `teacher_portal` 如何在审核链路中通过 `ruoyu.student` 访问和管理学生上传记录。

## 功能要求

- FR-01：教师可通过 `GetUploadRecords` 查询特定学生的上传记录列表，支持按状态筛选和分页
- FR-02：教师可通过 `GetUploadRecord` 获取单条上传记录的详情（含图片路径、状态、备注）
- FR-03：（已移除）原 `MarkUploadRecordAsReturned` 退回标记端点在旧审核流程退役后删除（2026-11-30）
- FR-04：教师可通过 `DeleteUploadRecordAfterReview` 在审核后删除记录
- FR-05：所有操作必须携带 `student_id`，student 校验记录归属防止越权
- FR-06：无效的 `record_id` 格式返回 `InvalidArgument`
- FR-07：记录不存在返回 `NotFound`

## 验收标准

- AC-FR-01：上传记录列表正确返回分页数据
- AC-FR-02：单条记录详情包含完整信息
- AC-FR-03：退回操作将状态更新为 RETURNED
- AC-FR-04：审核后删除操作成功删除记录
- AC-FR-05：错误 student_id 不返回其他学生数据

## 非功能要求

- 安全：必须校验 student_id 防止跨学生越权
- 性能：记录查询应在合理时间内返回
- 可观测性：日志应包含 teacher account_id 和操作的 record_id
