# UserPortalImageUpload — 详细需求规格

## 功能概述

本功能点定义 `user_portal` 如何把用户上传的图片交给 `ruoyu.student` 落成学生侧上传记录。portal 负责接入，student 负责业务真相。

## 功能要求

- FR-01：user_portal 必须先把原始图片写入 staging OSS，再把 staging 路径交给 student
- FR-02：portal 调用 student 时必须携带 `studentId`、`stagingPaths`、`comments` 等必要字段
- FR-03：student 必须基于 staging 内容完成指纹计算、去重、最终路径落盘与记录创建
- FR-04：student 创建成功后必须返回上传记录信息给 portal
- FR-05：student 创建失败时，portal 必须能把错误反馈给前端
- FR-06：portal 不得自己维护上传记录真相表，不得绕过 student 直接拼业务状态
- FR-07：student 在记录创建成功后，需要负责后续分析入队

## 验收标准

- AC-FR-01：portal 调 student 成功后，可以得到稳定的上传记录 ID
- AC-FR-02：同批 staging 图片进入 student 后会执行同批去重和历史去重
- AC-FR-03：student 处理 staging 成功后，staging 对象被清理或迁移到最终位置
- AC-FR-04：student 失败时，portal 不把失败上传伪装成成功记录
- AC-FR-05：上传记录状态、剩余图片、分析状态都以 student 返回为准

## 非功能要求

- 安全：portal 不在日志中泄露图片原文和长期有效访问地址
- 性能：上传记录创建接口应适配常见交互延迟（建议不超过 9 张图片）
- 可观测性：能够串联 portal 请求、student 记录 ID、后续分析链路
- 可维护性：portal 与 student 的交互使用稳定契约，不把 portal 页面字段直接绑定到 student 内部模型
