# OssObjectList — 任务与验证 (TASKS)

> 说明：OssObjectList 的生产代码已实现完成。以下任务面向代码审查、可测性验证与回归保障，每个任务都有一条可自动执行的命令或一组断言。

```json
[
  {
    "id": "T01",
    "depends_on": [],
    "action": "审查 StudentManagementGrpcServiceImpl.cs 中 ListOssObjects 方法：确认将 request.Bucket 强制转换为 Common.Oss.OssBucket 枚举，调用 ListObjectsWithBucketAsync，并将结果逐个映射为 OssObjectInfo proto 消息。",
    "files": [
      "src/Service/StudentManagementGrpcServiceImpl.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "关注 Proto OssBucket 到 Common.Oss.OssBucket 的枚举值映射是否一致。"
  },
  {
    "id": "T02",
    "depends_on": [],
    "action": "审查 ListOssObjects 中 LastModified 映射逻辑：确认 obj.LastModified.HasValue 时调用 ToUnixTimeSeconds()，否则返回 0。",
    "files": [
      "src/Service/StudentManagementGrpcServiceImpl.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "LastModified 为 DateTimeOffset? 类型，null 场景必须映射为 0。"
  },
  {
    "id": "T03",
    "depends_on": ["T01"],
    "action": "审查 proto 定义：确认 ListOssObjectsRequest、ListOssObjectsResponse、OssObjectInfo 消息定义与 03-DESIGN.md 2.1 节一致。",
    "files": [
      "src/Contract/Protos/student.proto"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "OssBucket 枚举值必须与 Common.Oss.OssBucket 一一对应。"
  },
  {
    "id": "T04",
    "depends_on": ["T01", "T02"],
    "action": "审查 IOssService.ListObjectsWithBucketAsync 签名与返回类型：确认返回 List<OssObjectInfo>，其中 OssObjectInfo 包含 ObjectPath / Size / LastModified 字段。",
    "files": [
      "../ruoyu.common/backend/Ruoyu.Study.Common/Oss/S3OssService.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "gRPC 响应中仅映射 ObjectPath / Size / LastModified 三个字段。"
  },
  {
    "id": "T05",
    "depends_on": ["T01", "T02", "T03", "T04"],
    "action": "运行一次完整的回归测试：对 OssObjectList 相关测试执行 dotnet test 并确保全部通过。",
    "files": [
      "tests/**/*OssObject*Tests.cs"
    ],
    "acceptance": "dotnet test --filter 'FullyQualifiedName~OssObjectList|FullyQualifiedName~ListOssObjects'",
    "notes": "若测试项目尚未创建，本任务同时包含'补齐 OssObjectListTests'子任务。"
  }
]
```

## 命令速查

在 `src/services/ruoyu.student/` 目录下执行：

```bash
# 构建
dotnet build --no-restore Ruoyu.Study.sln

# 按命名空间筛选运行
dotnet test --filter "FullyQualifiedName~OssObjectList"

# 按具体方法筛选
dotnet test --filter "FullyQualifiedName~ListOssObjects"
```

## 任务依赖图

```
T01 ─┬─ T04 ─┐
T02 ─┘        └─ T05
T03 ──────────┘
```
