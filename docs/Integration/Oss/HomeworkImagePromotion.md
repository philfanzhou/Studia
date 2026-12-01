# Homework 图片转正

- `POST /api/oss/homework-images/promote` 接收 `studentId`、`homeworkId`、1–9 个 `partIds`。
- 源路径固定为 `uploads/staging/{partId}/upload.jpg`，目标路径固定为 `uploads/homework/{homeworkId}/{studentId}/{partId}.jpg`。
- 全部复制成功后才删除暂存源；部分失败时删除本次新建目标。目标已存在时按幂等成功处理。
- `POST /api/oss/homework-images/delete` 只允许删除与 homework/student 专属前缀匹配的路径，用于 BFF 提交失败补偿。
- 一次性作业提交和周期性打卡的每日提交都使用以上两个接口，合同相同；打卡时 `homeworkId` 为该学生自己的打卡作业 ID。
- 已废弃的 `POST /api/oss/homework-review-images/promote` 与 `POST /api/oss/homework-review-images/delete` 已移除；批注保存不再经过 Student，也不会创建新的 `reviews/` 对象。
- `GET /api/oss/homework-image-content` 只接受 `uploads/homework/` 路径，供已在 Portal 边界完成作业归属校验的 BFF 同源读取 Canvas 原图；不向浏览器暴露内部 OSS 地址。

学生图片转正依据见 [ADR-0005](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0005-homework-image-promotion-and-reference-ownership.md)，当前批注 JSON 决定见 [ADR-0007](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0007-homework-annotation-current-document.md)。

## Teacher assignment images

`POST /api/oss/homework-assignment-images/promote` accepts the same
`studentId`, `homeworkId`, `partIds` body as student promotion, but writes only to
`uploads/homework_assignments/{homeworkId:D}/{studentId:D}/{partId:N}.jpg`.
The 1–9 part IDs must be GUIDs in N format. Existing destination objects make
promotion idempotent. Staging remains available for retrying an assignment save;
it is deleted with the permanent image when the reference is removed.

`POST /api/oss/homework-assignment-images/delete` accepts `studentId`,
`homeworkId`, `imagePaths`. Every path must exactly match this assignment prefix
and a 32-digit GUID filename; submission paths and traversal are rejected before
storage access. It deletes original files, all derived thumbnail sizes and the
corresponding retained staging images/thumbnails. Missing objects are safe to
retry; a false storage delete result returns HTTP 500, so Homework retains its
durable cleanup entry. The service never deletes an external link target.

Homework owns assignment references and the cleanup outbox. Student owns storage
operations only. Both routes are internal trusted-service routes; the Teacher
BFF checks identity, managed-student access and creator ownership before calling
promotion. The BFF registers durable cleanup with Homework before promotion;
successful assignment saves cancel those reservations. Failed or interrupted
saves are cleaned after a one-hour grace period. Deletion is driven by Homework
after its database transaction commits.
See [attachment lifecycle](https://github.com/philfanzhou/Exercita/blob/main/docs/database/tables/homework_attachment.md).
