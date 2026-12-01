# RemoveImagesFromRecord — 测试说明

## 重点测试场景

- 移除部分图片后记录保留
- 移除最后一张图片后记录删除
- 记录处于 Processing 状态时移除被拒绝
- 重复移除同一路径时保持幂等
- 错误 `recordId` 或 `studentId` 时不误删
- 记录已被删除时返回 `Success = false`
- OSS 删除失败时能留下可补偿信号

## 建议测试层级

- 单元测试：验证上传记录、指纹和 OSS 清理的组合逻辑
- 集成测试：验证 gRPC 入参到 student 领域服务的映射
- 回归测试：验证审核完成链路不会因回清失败而整体崩溃

## 关键断言

- `recordDeleted` 和 `remainingImageCount` 准确
- 指纹与记录状态一致
- 不发生跨学生误删
