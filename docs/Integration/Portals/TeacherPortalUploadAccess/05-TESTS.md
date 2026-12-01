# TeacherPortalUploadAccess — 测试说明

## 重点测试场景

- 查询学生的上传记录列表
- 获取单条上传记录详情
- 标记记录为 RETURNED
- 审核后删除记录
- 无效 record_id 格式返回 InvalidArgument
- 错误 student_id 不返回其他学生数据

## 建议测试层级

- 单元测试：验证 ImageUploadDomainService 的查询和状态管理逻辑
- 集成测试：验证 gRPC 入参到领域服务的映射
- 回归测试：验证审核链路中上传记录访问

## 关键断言

- 记录列表分页正确
- 退回后状态为 RETURNED
- 删除后记录不存在
- 跨学生越权被拒绝
