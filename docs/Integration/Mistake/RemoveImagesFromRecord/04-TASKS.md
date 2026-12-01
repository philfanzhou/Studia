# RemoveImagesFromRecord — 任务拆解

## 开发任务

- [ ] 确认 student 已提供 `RemoveImagesFromRecord` 统一入口
- [ ] 核对请求中 `recordId`、`studentId`、`imagePaths` 的校验规则
- [ ] 核对图片移除后指纹与 OSS 文件是否同步清理
- [ ] 核对记录清空后的整条记录删除逻辑
- [ ] 核对重复调用时是否具备幂等表现

## 文档任务

- [ ] 保持本功能点与 `DataOwnership.md` 的边界描述一致
- [ ] 保持本功能点与 `KeyFlows.md` 的审核回清时序一致

## 验证任务

- [ ] 验证部分图片移除
- [ ] 验证全部图片移除导致删记录
- [ ] 验证错误 studentId 不误删
