# UserPortalImageUpload — 任务拆解

## 开发任务

- [x] 确认 `user_portal` 先写 staging OSS 再调 student（portal 侧职责，student 侧已提供 UploadImagesByPaths RPC 接受 stagingPaths）
- [x] 核对 student 上传接口的入参与 portal 调用保持一致（已确认：UploadImagesByPaths 接受 student_id, staging_paths, comments）
- [x] 核对 student 成功后是否返回稳定记录 ID（已确认：UploadImagesResponse 含 UploadRecordDto，其中 id 为 Guid 字符串）
- [x] 核对 portal 是否把 student 失败正确反馈给前端（portal 侧职责，student 侧失败时 UploadImagesResponse.success=false 并含 duplicates 信息）
- [x] 核对 portal 未自行维护上传记录真相（portal 侧职责，student 侧为上传记录真相源）

## 文档任务

- [ ] 保持本功能点与 `SystemContext.md` 的 portal 定位一致
- [ ] 保持本功能点与 `Integration.md` 的边界描述一致

## 验证任务

- [ ] 验证成功上传后记录创建
- [ ] 验证重复图片被 student 拒绝
- [ ] 验证 student 失败时前端收到失败结果
