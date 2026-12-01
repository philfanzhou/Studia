# OssObjectDelete — 任务与验证 (TASKS)

> 说明：OssObjectDelete 的生产代码已实现完成。以下任务面向代码审查、可测性验证与回归保障，每个任务都有一条可自动执行的命令或一组断言。

```json
[
  {
    "id": "T01",
    "depends_on": [],
    "action": "审查 StudentManagementGrpcServiceImpl.cs 中 DeleteOssObject 方法：确认参数校验（object_path 非空）、指纹清理（try/catch 容错）、数据库保存、OSS 删除的执行顺序。",
    "files": [
      "src/Service/StudentManagementGrpcServiceImpl.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "指纹清理异常被 try/catch 捕获，不阻塞 OSS 删除。"
  },
  {
    "id": "T02",
    "depends_on": [],
    "action": "审查 DeleteOssObject 中指纹清理容错逻辑：确认 try/catch 块静默捕获异常（不记录日志），不阻塞后续 OSS 删除流程。",
    "files": [
      "src/Service/StudentManagementGrpcServiceImpl.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "指纹清理异常被静默捕获，代码中仅有注释说明，无日志记录。"
  },
  {
    "id": "T03",
    "depends_on": [],
    "action": "审查 ImageFingerprintRepository.cs 中 RemoveByOssPathAsync 实现：确认查询 oss_path 匹配的记录并调用 RemoveRange，使用 ConfigureAwait(false)。",
    "files": [
      "src/Database/Repositories/ImageFingerprintRepository.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "无匹配记录时 RemoveRange 传入空列表，不报错。"
  },
  {
    "id": "T04",
    "depends_on": [],
    "action": "审查 proto 定义：确认 DeleteOssObjectRequest 和 BoolResponse 消息定义与 03-DESIGN.md 2.1 节一致。",
    "files": [
      "src/Contract/Protos/student.proto"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "BoolResponse 为通用消息，被多个 rpc 复用。"
  },
  {
    "id": "T05",
    "depends_on": ["T01", "T03", "T04"],
    "action": "审查 DeleteOssObject 的 BoolResponse 映射：确认 deleted=true 时 Success=true 且 ErrorMessage=''，deleted=false 时 Success=false 且 ErrorMessage='Failed to delete object'。",
    "files": [
      "src/Service/StudentManagementGrpcServiceImpl.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "ErrorMessage 在成功时应为空字符串。"
  },
  {
    "id": "T06",
    "depends_on": ["T01", "T02", "T03", "T04", "T05"],
    "action": "运行一次完整的回归测试：对 OssObjectDelete 相关测试执行 dotnet test 并确保全部通过。",
    "files": [
      "tests/**/*OssObjectDelete*Tests.cs"
    ],
    "acceptance": "dotnet test --filter 'FullyQualifiedName~OssObjectDelete|FullyQualifiedName~DeleteOssObject'",
    "notes": "若测试项目尚未创建，本任务同时包含'补齐 OssObjectDeleteTests'子任务。"
  }
]
```

## 命令速查

在 `src/services/ruoyu.student/` 目录下执行：

```bash
# 构建
dotnet build --no-restore Ruoyu.Study.sln

# 按命名空间筛选运行
dotnet test --filter "FullyQualifiedName~OssObjectDelete"

# 按具体方法筛选
dotnet test --filter "FullyQualifiedName~DeleteOssObject"
```

## 任务依赖图

```
T01 ─┬─ T05 ─┐
T02 ─┤        └─ T06
T03 ─┤
T04 ─┘
```
