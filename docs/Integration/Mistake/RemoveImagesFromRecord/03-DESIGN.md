# RemoveImagesFromRecord — 设计说明

## 目录位置

```text
src/services/ruoyu.student/docs/Integration/Mistake/RemoveImagesFromRecord/
├── 01-FEATURE.md
├── 02-SPEC.md
├── 03-DESIGN.md
├── 04-TASKS.md
├── 05-TESTS.md
└── 06-CONVENTIONS.md
```

## 交互双方

- 调用方：`ruoyu.mistake`
- 被调用方：`ruoyu.student`
- 典型触发者：审核完成、回收已消费图片
- 协议：gRPC

## 推荐实现边界

- `ruoyu.mistake` 只持有 `recordId`、`studentId`、`imagePaths`
- `ruoyu.student` 负责定位上传记录并执行移除
- 指纹清理和 OSS 删除由 student 一侧统一处理

## 数据流

1. mistake 在审核完成后发起 `RemoveImagesFromRecord`
2. student 校验 `recordId + studentId`
3. student 检查记录状态，若为 Processing 则拒绝移除
4. student 从上传记录中移除指定路径
5. student 删除对应指纹与 OSS 对象
6. 若无剩余图片，则删除整条上传记录
7. student 返回 `recordDeleted` 与 `remainingImageCount`

## 幂等策略

- 重复调用同一批路径时，目标路径已不存在也不应导致整条请求失败
- 记录已被删除时，返回 `Success = false`（ErrorMessage = "Record not found"），调用方需按业务语义判断是否视为已达目标状态

## 错误处理

- 错误记录 ID / studentId：返回明确失败结果，不误删
- 记录状态为 Processing：返回 `Success = false`，拒绝移除
- OSS 删除失败：记录错误并保留补偿能力
- 数据库写入失败：不得假报成功

## 边界决策

- mistake 不直接写 student 数据库
- student 不接管 mistake 的审核状态
- 该交互只处理"上传容器清理"，不处理错题业务主状态
