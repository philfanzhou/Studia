# ruoyu.student 关键跨服务流程

## 1. 登录后解析可操作学生

适用场景：`user_portal`、`teacher_portal`

```text
User            Portal          Identity            Student
 |                |                 |                   |
 |---login------->|                 |                   |
 |                |---validate----->|                   |
 |                |<--account_id---|                   |
 |                |---GetStudentsByIdentityAccountId-->|
 |                |<--student_list--|                   |
 |<--selectable---|                 |                   |
    student ctx
```

关键点：

- 登录与会话归 Identity / Portal
- 学生上下文归 `student`
- `student` 返回的是学生域数据，不是账户认证数据

## 2. Uploading and processing mistake images

1. User Portal stages the images through Student and submits the upload.
2. Student records the paths, classifications and fingerprints.
3. Emenda scans Processing uploads, analyzes the mistake images and copies them into its own object prefix.
4. Emenda reports the processed paths. Student removes those paths from the source upload and deletes the record when it becomes empty.

See the [polling and removal contract](../Integration/Mistake/README.md).

## 3. Staff review

The staff Portal authorizes the teacher and sends the review to Emenda using the Portal API key. Emenda stores the decision and keeps the images under its own object prefix, including rejected items. See [ADR-0031](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0031-retire-mistake-to-emenda.md).

## 4. 后台维护学生主数据

适用场景：User Portal 管理端（`/console/`，ADR-0030；原 Ruoyu.Admin 已停用）

```text
Admin     Portal     Identity    Student
  |          |          |          |
  |--create-->|         |          |
  |          |--resolve_account-->|
  |          |<--account_info----|
  |          |--CreateStudent-->|
  |          |<--student-------|
  |<--result-|          |          |
```

关键点：

- Identity 账户信息归 Identity
- 学生与账户映射归 `student`
- 后台页面展示可能拼接 Identity 用户名，但不把用户名持久化为 student 主数据

## 5. 读这些流程时要注意什么

- Portal 是 BFF，不是学生主数据源
- `student` 不是错题主数据源
- Student owns upload records and Emenda owns mistake items.
- OSS 不是业务真相来源，只是对象存储
