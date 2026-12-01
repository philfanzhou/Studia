# UserPortalImageUpload

## 功能名称和一句话概括

UserPortalImageUpload — `user_portal` 把学生上传的图片先写入 staging OSS，再通过 gRPC 调用 `ruoyu.student` 创建学生侧上传记录并启动分析链路。

## 所属功能块

- 功能块：`Integration / Portals`
- 方向：`user_portal -> student`

## 核心用户故事

1. **学生上传错题图片**：作为学生，我在 user portal 上传图片后（建议不超过 9 张，为 VL 分析能力边界），希望系统能创建一条上传记录，并进入后续自动分析流程。
2. **portal 不直接持有上传真相**：作为架构设计者，我希望 portal 只负责接入和展示，真正的上传记录、去重和状态都由 student 主责。

## 关键验收条件摘要

- AC-1：user_portal 通过 gRPC 调用 student 的上传接口
- AC-2：portal 传给 student 的是 staging 路径、学生 ID、备注等必要数据
- AC-3：student 成功创建上传记录后返回记录信息给 portal
- AC-4：student 负责后续指纹计算、状态管理和分析入队
- AC-5：portal 上传失败或 student 调用失败时，错误能反馈给前端

## 范围外

- 不实现浏览器端上传组件细节
- 不实现 OSS 基础设施 SDK
- 不实现 VL 分析算法本身
- 不在 portal 内维护上传记录真相表

## 文档索引

- [02-SPEC.md](./02-SPEC.md)
- [03-DESIGN.md](./03-DESIGN.md)
- [04-TASKS.md](./04-TASKS.md)
- [05-TESTS.md](./05-TESTS.md)
- [06-CONVENTIONS.md](./06-CONVENTIONS.md)
