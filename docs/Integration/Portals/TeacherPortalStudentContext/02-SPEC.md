# TeacherPortalStudentContext — 详细需求规格

## 功能概述

本功能点定义 `teacher_portal` 如何在教师登录后通过 `ruoyu.student` 获取学生上下文。与 user_portal 类似，但教师侧重于审核和管理场景。

## 功能要求

- FR-01：portal 必须在教师登录后，使用 Identity 账户 ID 调用 `GetStudentsByIdentityAccountId`
- FR-02：教师可通过 `GetStudent(student_id)` 获取特定学生详细信息
- FR-03：教师可通过 `GetStudentOpenSubjects` 查询学生的开放学科
- FR-04：student 不验证教师是否有权查看特定学生，权限由 portal 或上层控制
- FR-05：无效的 student_id 格式应返回 `InvalidArgument` 错误
- FR-06：不存在的 student_id 应返回 `NotFound` 错误

## 验收标准

- AC-FR-01：教师登录后能获取到关联学生列表
- AC-FR-02：获取特定学生信息时返回完整 `StudentDto`
- AC-FR-03：学生不存在时返回 `NotFound` 而非空对象
- AC-FR-04：开放学科查询正确返回学生的有效学科

## 非功能要求

- 安全：student 不暴露其他教师的关联学生
- 性能：单次学生查询应在合理时间内返回
- 可观测性：日志应包含 teacher account_id 和查询的 student_id
