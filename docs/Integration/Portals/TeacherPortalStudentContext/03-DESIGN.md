# TeacherPortalStudentContext — 设计说明

## 目录位置

```text
src/services/ruoyu.student/docs/Integration/Portals/TeacherPortalStudentContext/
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
- 协议：gRPC（StudentManagementGrpcService）
- 前置依赖：Identity 认证完成

## 推荐实现边界

- `teacher_portal` 负责登录流程和教师权限控制
- `teacher_portal` 从 Identity 获取 account_id 后调用 student
- `ruoyu.student` 只提供学生域数据，不处理教师权限

## 数据流

1. 教师在 teacher_portal 登录
2. portal 通过 Identity 验证获取 `identity_account_id`
3. portal 调用 `GetStudentsByIdentityAccountId(account_id)` 获取关联学生
4. 教师选择特定学生后，portal 调用 `GetStudent(student_id)` 获取详情
5. 审核场景中，portal 调用 `GetStudentOpenSubjects` 了解学生学科情况

## 错误处理

- 无效 account_id/student_id 格式：返回 `InvalidArgument`
- 学生不存在：返回 `NotFound`
- 教师无关联学生：返回空列表

## 边界决策

- student 不负责教师权限验证
- 教师可查看的学生范围由 portal 或上层权限系统控制
- student 不区分 user_portal 和 teacher_portal 的调用来源
