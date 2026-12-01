# UserPortalImageUpload — 设计说明

## 目录位置

```text
src/services/ruoyu.student/docs/Integration/Portals/UserPortalImageUpload/
├── 01-FEATURE.md
├── 02-SPEC.md
├── 03-DESIGN.md
├── 04-TASKS.md
├── 05-TESTS.md
└── 06-CONVENTIONS.md
```

## 交互双方

- 调用方：`user_portal`
- 被调用方：`ruoyu.student`
- 协议：gRPC
- 辅助基础设施：OSS staging

## 推荐实现边界

- `user_portal` 负责接浏览器上传请求
- `user_portal` 先把图片写入 staging OSS
- `ruoyu.student` 根据 staging 路径创建上传记录
- 上传记录、指纹、状态和分析入队都归 student

## 数据流

1. 浏览器把图片传到 `user_portal`
2. `user_portal` 将图片写入 staging OSS
3. `user_portal` 调用 student 上传接口并传入 staging 路径
4. student 下载 staging 内容、计算哈希、做去重
5. student 将图片移动或复制到最终业务路径
6. student 创建 `image_upload_record` 和 `image_fingerprint`
7. student 清理 staging 并触发分析入队
8. student 返回记录信息给 `user_portal`

## 错误处理

- portal 上传 staging 失败：不调用 student，直接返回前端失败
- student 校验或去重失败：portal 返回业务失败信息
- student 处理 staging 失败：必须避免出现“前端看到成功但 student 没记录”的假成功

## 边界决策

- portal 不保存上传真相表
- portal 不负责图片指纹
- student 不关心浏览器页面状态
- staging OSS 只是过渡区，不是长期真相源
