[
  {
    "id": "T-01",
    "title": "代码审查：Worker 主循环与异常处理",
    "type": "code-review",
    "description": "检查 FingerprintCleanupWorker.ExecuteAsync 中 try/catch 是否正确包裹 CleanupAsync 调用，CancellationToken 是否贯穿 Task.Delay，启动延迟 2 分钟是否使用 TimeSpan.FromMinutes(2)。",
    "target": "src/Host/Services/ImageUpload/FingerprintCleanupWorker.cs",
    "checkpoints": [
      "主循环 while (!stoppingToken.IsCancellationRequested) 结构正确",
      "CleanupAsync 调用被 try/catch(Exception) 包裹",
      "Task.Delay 接收 stoppingToken",
      "启动延迟为 2 分钟，位置在首次 CleanupAsync 之前"
    ],
    "acceptance": "dotnet test --filter \"FullyQualifiedName~FingerprintCleanupWorkerTests\""
  },
  {
    "id": "T-02",
    "title": "代码审查：CleanupAsync 与 DI Scope 创建",
    "type": "code-review",
    "description": "确认 CleanupAsync 中通过 _serviceProvider.CreateScope() 创建 Scope，并从 Scope 中解析 IOptions、两个 Repository、IOssService、IUnitOfWork；确认 scope 使用 using 语句在方法结束时释放。",
    "target": "src/Host/Services/ImageUpload/FingerprintCleanupWorker.cs",
    "checkpoints": [
      "using var scope = _serviceProvider.CreateScope() 存在",
      "从 scope.ServiceProvider 获取所有依赖，而非直接从构造注入的根 IServiceProvider",
      "4 个状态（UnderReview/Failed/Returned/Pending）均被调用 CleanupByStatusAsync",
      "cutoff 计算使用 now.AddDays(-options.XxxRetentionDays)"
    ],
    "acceptance": "dotnet test --filter \"FullyQualifiedName~FingerprintCleanupWorkerTests\""
  },
  {
    "id": "T-03",
    "title": "代码审查：CleanupByStatusAsync 批量处理",
    "type": "code-review",
    "description": "检查 while 循环查询 GetExpiredRecordsAsync(status, cutoff, batchSize)，每条记录依次删除指纹→删除记录→SaveChanges→删除 OSS；OSS 删除走 SafeDeleteOssFilesAsync。",
    "target": "src/Host/Services/ImageUpload/FingerprintCleanupWorker.cs",
    "checkpoints": [
      "外层 while 循环检查 cancellationToken.IsCancellationRequested",
      "GetExpiredRecordsAsync 参数顺序正确（status, cutoff, batchSize）",
      "返回 records.Count == 0 时 break",
      "单条记录的清理顺序：RemoveByUploadRecordId → Delete → SaveChanges → SafeDeleteOssFiles",
      "ImagePaths 为空时跳过 OSS 删除分支，不抛异常"
    ],
    "acceptance": "dotnet test --filter \"FullyQualifiedName~FingerprintCleanupWorkerTests\""
  },
  {
    "id": "T-04",
    "title": "代码审查：SafeDeleteOssFilesAsync 的异常静默",
    "type": "code-review",
    "description": "检查 SafeDeleteOssFilesAsync 中 foreach(path) 内部对 ossService.DeleteAsync(path) 有 try/catch，异常被吞掉不回抛。",
    "target": "src/Host/Services/ImageUpload/FingerprintCleanupWorker.cs",
    "checkpoints": [
      "foreach 循环包裹了每个 path 的 DeleteAsync 调用",
      "catch 块为空或只记录，不 throw",
      "方法为 static async Task"
    ],
    "acceptance": "dotnet test --filter \"FullyQualifiedName~FingerprintCleanupWorkerTests\""
  },
  {
    "id": "T-05",
    "title": "代码审查：FingerprintCleanupOptions 默认值",
    "type": "code-review",
    "description": "检查配置类各字段默认值：IntervalHours=6、CompletedRetentionDays=30（对应 UnderReview 状态）、FailedRetentionDays=7、ReturnedRetentionDays=30、StalePendingRetentionDays=7、BatchSize=500。",
    "target": "src/Host/Services/ImageUpload/FingerprintCleanupWorker.cs",
    "checkpoints": [
      "6 个字段默认值正确",
      "全部为 int 类型，使用 object initializer 赋默认值"
    ],
    "acceptance": "dotnet test --filter \"FullyQualifiedName~FingerprintCleanupWorkerTests\""
  },
  {
    "id": "T-06",
    "title": "代码审查：Program.cs 中服务注册",
    "type": "code-review",
    "description": "检查 Program.cs 是否调用 builder.Services.Configure<FingerprintCleanupOptions>(Configuration.GetSection(\"FingerprintCleanup\"))，并以 AddHostedService<FingerprintCleanupWorker>() 注册。",
    "target": "src/Host/Program.cs",
    "checkpoints": [
      "Configure<FingerprintCleanupOptions> 绑定到 FingerprintCleanup 配置节",
      "AddHostedService<FingerprintCleanupWorker>() 存在",
      "是否有环境条件（仅 PostgreSQL）需要关注"
    ],
    "acceptance": "dotnet test --filter \"FullyQualifiedName~FingerprintCleanupWorkerTests\""
  },
  {
    "id": "T-07",
    "title": "代码审查：日志输出",
    "type": "code-review",
    "description": "检查 LogInformation / LogError 调用点：服务启动、每次清理开始、各状态清理完成（带 count/statusLabel/cutoff）、本次清理总数、异常发生时。",
    "target": "src/Host/Services/ImageUpload/FingerprintCleanupWorker.cs",
    "checkpoints": [
      "ExecuteAsync 中有 startup log",
      "CleanupAsync 开始与结束各一条 log",
      "CleanupByStatusAsync 当 totalDeleted > 0 输出状态/数量/cutoff log",
      "异常路径有 LogError(ex, \"...\")"
    ],
    "acceptance": "dotnet test --filter \"FullyQualifiedName~FingerprintCleanupWorkerTests\""
  },
  {
    "id": "T-08",
    "title": "编译验证：dotnet build 成功",
    "type": "build-verify",
    "description": "在 src/services/ruoyu.student 目录执行 dotnet build -c Release，确认零编译错误、零警告（或警告未新增）。",
    "target": "src/services/ruoyu.student",
    "checkpoints": [
      "dotnet build -c Release 退出码为 0",
      "无 CSxxxx 错误",
      "无 CAxxxx / StyleCop 新增警告"
    ],
    "acceptance": "dotnet build -c Release"
  },
  {
    "id": "T-09",
    "title": "测试验证：运行全部单元测试",
    "type": "test-verify",
    "description": "在 src/services/ruoyu.student 目录执行 dotnet test --filter \"FullyQualifiedName~FingerprintCleanupWorkerTests\"，确认全部通过。",
    "target": "src/services/ruoyu.student",
    "checkpoints": [
      "所有 [Fact] 方法全部通过",
      "退出码为 0",
      "测试数量 ≥ 6"
    ],
    "acceptance": "dotnet test --filter \"FullyQualifiedName~FingerprintCleanupWorkerTests\""
  },
  {
    "id": "T-10",
    "title": "文档一致性审查：FEATURE/SPEC/DESIGN 与代码一致",
    "type": "doc-review",
    "description": "对比本目录 01-FEATURE.md、02-SPEC.md、03-DESIGN.md 中列出的保留期、批大小、启动延迟、循环间隔是否与实际代码一致；不一致处标记为缺陷。",
    "target": "docs/modules/ImageUpload/FingerprintCleanup/*.md vs src/Host/Services/ImageUpload/FingerprintCleanupWorker.cs",
    "checkpoints": [
      "保留期默认值与文档一致",
      "批大小默认值与文档一致",
      "启动延迟、循环间隔与文档一致",
      "状态枚举映射与文档一致"
    ],
    "acceptance": "dotnet test --filter \"FullyQualifiedName~FingerprintCleanupWorkerTests\""
  }
]
