# OssPathQuery — 任务与验证 (TASKS)

> 说明：OssPathQuery 的生产代码已实现完成。以下任务面向代码审查、可测性验证与回归保障，每个任务都有一条可自动执行的命令或一组断言。

```json
[
  {
    "id": "T01",
    "depends_on": [],
    "action": "审查 StudentManagementGrpcServiceImpl.cs 中 GetRegisteredOssPaths 方法：确认调用 _fingerprintRepository.GetAllOssPathsAsync()，并将结果添加到 response.Paths 中。",
    "files": [
      "src/Service/StudentManagementGrpcServiceImpl.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "方法接收 Empty 请求，返回 GetRegisteredOssPathsResponse。"
  },
  {
    "id": "T02",
    "depends_on": [],
    "action": "审查 ImageFingerprintRepository.cs 中 GetAllOssPathsAsync 实现：确认使用 Select(f => f.OssPath).Distinct().ToListAsync()，且使用 ConfigureAwait(false)。",
    "files": [
      "src/Database/Repositories/ImageFingerprintRepository.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "Distinct() 确保路径去重；ConfigureAwait(false) 避免死锁。"
  },
  {
    "id": "T03",
    "depends_on": [],
    "action": "审查 proto 定义：确认 GetRegisteredOssPaths rpc、Empty 请求、GetRegisteredOssPathsResponse 消息定义与 03-DESIGN.md 2.1 节一致。",
    "files": [
      "src/Contract/Protos/student.proto"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "Empty 为自定义消息类型，非 google.protobuf.Empty。"
  },
  {
    "id": "T04",
    "depends_on": ["T02"],
    "action": "审查 StudentDbContext.cs：确认 image_fingerprint 表存在 idx_image_fingerprint_oss_path 索引（或等效的 OssPath 索引配置）。",
    "files": [
      "src/Database/StudentDbContext.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "索引存在性需在集成测试中通过 SQL 查询验证。"
  },
  {
    "id": "T05",
    "depends_on": ["T01", "T02", "T03", "T04"],
    "action": "运行一次完整的回归测试：对 OssPathQuery 相关测试执行 dotnet test 并确保全部通过。",
    "files": [
      "tests/**/*OssPath*Tests.cs"
    ],
    "acceptance": "dotnet test --filter 'FullyQualifiedName~OssPathQuery|FullyQualifiedName~GetRegisteredOssPaths'",
    "notes": "若测试项目尚未创建，本任务同时包含'补齐 OssPathQueryTests'子任务。"
  }
]
```

## 命令速查

在 `src/services/ruoyu.student/` 目录下执行：

```bash
# 构建
dotnet build --no-restore Ruoyu.Study.sln

# 按命名空间筛选运行
dotnet test --filter "FullyQualifiedName~OssPathQuery"

# 按具体方法筛选
dotnet test --filter "FullyQualifiedName~GetRegisteredOssPaths"
```

## 任务依赖图

```
T01 ────────────┐
T02 ─┬─ T04 ────┴─ T05
T03 ─┘
```
