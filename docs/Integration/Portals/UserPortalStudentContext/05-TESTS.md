# UserPortalStudentContext — 测试说明

## 重点测试场景

- 登录后获取关联学生列表
- 列表中包含默认学生标记
- 设置默认学生后标记更新
- 查询开放学科只返回有效学科
- 无效 account_id 格式返回 InvalidArgument

## 建议测试层级

- 单元测试：验证 StudentUserMappingDomainService 的查询逻辑
- 集成测试：验证 gRPC 入参到领域服务的映射
- 回归测试：验证登录后学生上下文切换流程

## 关键断言

- 返回的学生列表与 mapping 表一致
- `is_default` 标记正确
- 开放学科的 `is_active` 状态正确
