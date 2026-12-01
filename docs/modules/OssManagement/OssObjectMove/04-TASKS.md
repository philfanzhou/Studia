# OssObjectMove — 任务与验证 (TASKS)

> 说明：OssObjectMove 的生产代码已实现完成。以下任务面向代码审查、可测性验证与回归保障，每个任务都有一条可自动执行的命令或一组断言。

```json
[
  {
    "id": "T01",
    "depends_on": [],
    "action": "审查 StudentManagementGrpcServiceImpl.cs 中 MoveOssObject 方法：确认参数校验（source_path 非空、dest_bucket 不为 Unspecified/Uploads）、路径转换逻辑、复制 → 删除执行顺序。",
    "files": [
      "src/Service/StudentManagementGrpcServiceImpl.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "关注路径转换逻辑：uploads/ 前缀替换 vs 添加前缀。"
  },
  {
    "id": "T02",
    "depends_on": [],
    "action": "审查 MoveOssObject 中路径转换逻辑：确认 sourcePath.StartsWith(\"uploads/\", OrdinalIgnoreCase) 时替换前缀为 destPrefix，否则添加 destPrefix/ 前缀。",
    "files": [
      "src/Service/StudentManagementGrpcServiceImpl.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "Substring(7) 对应 \"uploads\" 的长度（不含尾部 /）。"
  },
  {
    "id": "T03",
    "depends_on": [],
    "action": "审查 MoveOssObject 中错误处理：确认 CopyObjectAsync 失败时抛 RpcException(Internal) 且不调用 DeleteAsync；DeleteAsync 失败时抛 RpcException(Internal) 且消息包含 'copied but failed to delete source'。",
    "files": [
      "src/Service/StudentManagementGrpcServiceImpl.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "部分失败（复制成功但删除失败）时目标文件已存在，需运维手动处理。"
  },
  {
    "id": "T04",
    "depends_on": [],
    "action": "审查 proto 定义：确认 MoveOssObjectRequest、MoveOssObjectResponse 消息定义与 03-DESIGN.md 2.1 节一致。",
    "files": [
      "src/Contract/Protos/student.proto"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "MoveOssObjectResponse 包含 success 和 new_path 字段。"
  },
  {
    "id": "T05",
    "depends_on": [],
    "action": "审查 IOssService.CopyObjectAsync 签名：确认参数为 (string sourcePath, string destPath)，返回 Task（非 Task<bool>）。",
    "files": [
      "../ruoyu.common/backend/Ruoyu.Study.Common/Oss/S3OssService.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "CopyObjectAsync 失败时抛异常而非返回 false。"
  },
  {
    "id": "T06",
    "depends_on": ["T01", "T02", "T03", "T04", "T05"],
    "action": "运行一次完整的回归测试：对 OssObjectMove 相关测试执行 dotnet test 并确保全部通过。",
    "files": [
      "tests/**/*OssObjectMove*Tests.cs"
    ],
    "acceptance": "dotnet test --filter 'FullyQualifiedName~OssObjectMove|FullyQualifiedName~MoveOssObject'",
    "notes": "若测试项目尚未创建，本任务同时包含'补齐 OssObjectMoveTests'子任务。"
  }
]
```

## 命令速查

在 `src/services/ruoyu.student/` 目录下执行：

```bash
# 构建
dotnet build --no-restore Ruoyu.Study.sln

# 按命名空间筛选运行
dotnet test --filter "FullyQualifiedName~OssObjectMove"

# 按具体方法筛选
dotnet test --filter "FullyQualifiedName~MoveOssObject"
```

## 任务依赖图

```
T01 ─┐
T02 ─┤
T03 ─┴─ T06
T04 ─┘
T05 ─┘
```
