# SubmitMistakeUpload — 约定

## 命名约定

- 功能块名使用外部系统域名：`Mistake`
- 功能点名使用交互动作：`SubmitMistakeUpload`
- 文档名固定为 `01` 到 `06`

## 交互约定

- 只写 student 侧需要负责的字段
- 幂等键明确写成 `sourceUploadId`
- 不把 mistake 内部表结构写成 student 的实现细节

## 日志约定

- 记录 `studentId`、`sourceUploadId`、图片数量
- 不记录图片二进制内容
- 不在日志中展开完整业务正文
