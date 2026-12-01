# TeacherPortalStudentContext — 测试说明

## 重点测试场景

- 教师登录后获取关联学生列表
- 获取特定学生的详细信息
- 学生不存在时返回 NotFound
- 查询学生的开放学科
- 无效 student_id 格式返回 InvalidArgument

## 建议测试层级

- 单元测试：验证 StudentProfileDomainService 的查询逻辑
- 集成测试：验证 gRPC 入参到领域服务的映射
- 回归测试：验证教师审核链路中学生上下文获取

## 关键断言

- 返回的学生信息完整（id, name, grade 等）
- NotFound 错误码正确
- 开放学科状态正确
