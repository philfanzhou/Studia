# Portals

> **历史消费方说明**：原 `Ruoyu.Admin`（Admin Portal）曾按 [ADR-0010](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0010-extract-ruoyu-admin.md) 迁出为独立仓库，并已按 [ADR-0030](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0030-portal-hosted-administration.md) 停用：其学生档案、Account Mapping、开放学科与上传记录管理调用改由 User Portal 管理端发出，存储审计引用快照等其余调用已无调用方。原先逐条描述这些 Ruoyu.Admin 调用的 `AdminPortal*` 功能点文档已随之删除；**端点契约仍由本服务主责**，当前管理消费方见 [AdminConsole](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/user_portal/docs/modules/AdminConsole.md)。
>
> **协议描述已过期**：本文中以 gRPC 描述的交互在实际实现中已改为 HTTP/JSON，gRPC 已整体移除。这是迁出前就已存在的文档漂移，尚未逐条重新核对；当前实现事实以本服务的 `Controllers/` 与路由配置为准。


本功能块描述各 portal 调用 `ruoyu.student` 的交互点。

当前功能点：

- [UserPortalImageUpload](./UserPortalImageUpload/01-FEATURE.md)
- [UserPortalStudentContext](./UserPortalStudentContext/01-FEATURE.md)
- [TeacherPortalStudentContext](./TeacherPortalStudentContext/01-FEATURE.md)
- [TeacherPortalUploadAccess](./TeacherPortalUploadAccess/01-FEATURE.md)
