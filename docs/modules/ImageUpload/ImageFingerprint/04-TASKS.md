# ImageFingerprint — 任务与验证 (TASKS)

> 说明：ImageFingerprint 的生产代码已实现完成。以下任务面向代码审查、可测性验证与回归保障，每个任务都有一条可自动执行的命令或一组断言。

```json
[
  {
    "id": "T01",
    "depends_on": [],
    "action": "审查 ImageFingerprintModel.cs：确认 ImageFingerprintModel / DuplicateImageInfo / ImageExistenceResult 字段名与类型与 03-DESIGN.md 2.1 节一致，确认 Hash 长度约定为 64 位小写 hex、StudentId 为字符串。",
    "files": [
      "src/Domain/Models/ImageFingerprintModel.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "该文件为 POCO，不包含业务逻辑；关注点为字段命名与默认值。"
  },
  {
    "id": "T02",
    "depends_on": [],
    "action": "审查 IImageFingerprintRepository.cs：确认 6 个公开方法签名与 03-DESIGN.md 2.2 节完全一致（AddRangeAsync / GetByHashesAndStudentIdAsync / RemoveByUploadRecordIdAsync / RemoveByOssPathAsync / ExistsByOssPathAsync / GetAllOssPathsAsync）。",
    "files": [
      "src/Domain/Repositories/IImageFingerprintRepository.cs"
    ],
    "acceptance": "dotnet build --no-restore Ruoyu.Study.sln",
    "notes": "一旦发布，改动签名需要走接口版本化流程；当前不允许破坏性变更。"
  },
  {
    "id": "T03",
    "depends_on": ["T02"],
    "action": "审查 ImageFingerprintRepository.cs：确认每个方法在将 Entity 与 Model 互相映射时字段一一对应，尤其 UploadRecordId / OssPath / StudentId 未遗漏；确认 ConfigureAwait(false) 使用一致。",
    "files": [
      "src/Database/Repositories/ImageFingerprintRepository.cs"
    ],
    "acceptance": "dotnet test --filter FullyQualifiedName~ImageFingerprintRepositoryTests",
    "notes": "如果测试项目尚未创建，本任务同时包含'补齐 ImageFingerprintRepositoryTests'子任务。"
  },
  {
    "id": "T04",
    "depends_on": [],
    "action": "审查 StudentDbContext.cs：确认 ImageFingerprintEntity 的 (hash, student_id) 联合索引、upload_record_id 索引、以及 DeleteBehavior.Cascade 的外键配置与 02-SPEC.md 2.6 节一致。",
    "files": [
      "src/Database/StudentDbContext.cs"
    ],
    "acceptance": "dotnet ef migrations list --project src/Database --startup-project src/Web 2>&1 | Select-String -Pattern 'AddImageUploadTables'",
    "notes": "确认迁移文件 20260503023934_AddImageUploadTables.cs 已生成并对应上述约束。"
  },
  {
    "id": "T05",
    "depends_on": [],
    "action": "审查 ImageUploadDomainService.cs 中 ComputeSha256Hash 的实现：确认使用 SHA256.HashData + Convert.ToHexString().ToLowerInvariant()；不使用 MD5、不自定义算法。",
    "files": [
      "src/Domain/Services/ImageUploadDomainService.cs"
    ],
    "acceptance": "dotnet test --filter FullyQualifiedName~ComputeSha256Hash",
    "notes": "ComputeSha256Hash 为 private static，必须通过公开方法路径覆盖；建议在测试中构造最小输入（空 byte[]、固定字节）来间接验证。"
  },
  {
    "id": "T06",
    "depends_on": ["T05"],
    "action": "审查 UploadImagesAsync / UploadImagesFromStagingAsync / AppendImagesToRecordAsync 三个入口：确认它们都先经过 ComputeSha256Hash → seenHashes 同批去重 → GetByHashesAndStudentIdAsync 跨批去重；失败时走 SafeDeleteOssFilesAsync 回滚。",
    "files": [
      "src/Domain/Services/ImageUploadDomainService.cs"
    ],
    "acceptance": "dotnet test --filter 'FullyQualifiedName~UploadImagesAsync|FullyQualifiedName~UploadImagesFromStagingAsync|FullyQualifiedName~AppendImagesToRecordAsync'",
    "notes": "三个方法去重逻辑重复度较高，后续可抽取私有辅助方法，但不在本次任务范围。"
  },
  {
    "id": "T07",
    "depends_on": [],
    "action": "审查 DeleteUploadRecordAsync / DeleteUploadRecordAfterReviewAsync：确认 RemoveByUploadRecordIdAsync 与 UploadRecord 删除在同一 SaveChangesAsync 之前；确认 OSS 删除为可选、事务外。",
    "files": [
      "src/Domain/Services/ImageUploadDomainService.cs"
    ],
    "acceptance": "dotnet test --filter FullyQualifiedName~DeleteUploadRecordAsync",
    "notes": "OSS 删除失败不应回滚数据库。"
  },
  {
    "id": "T08",
    "depends_on": [],
    "action": "审查 RemoveImagesFromRecordAsync / RemoveImageFromRecordAsync：确认被移除图片的 ossPath 会调用 RemoveByOssPathAsync；若移除的是最后一张图片会走 RemoveByUploadRecordIdAsync + 记录删除。",
    "files": [
      "src/Domain/Services/ImageUploadDomainService.cs"
    ],
    "acceptance": "dotnet test --filter 'FullyQualifiedName~RemoveImagesFromRecordAsync|FullyQualifiedName~RemoveImageFromRecordAsync'",
    "notes": "剩余图片的 ImagePaths 索引应与 image_fingerprint.image_index 保持同步。"
  },
  {
    "id": "T09",
    "depends_on": [],
    "action": "审查 RotateUploadImageAsync：确认旋转后 ComputeSha256Hash 重新计算、旧 ossPath 的指纹被 RemoveByOssPathAsync 删除、新指纹通过 AddRangeAsync 写入、record.ImagePaths 与 UpdatedAt 更新、并在同一 SaveChangesAsync 中提交。",
    "files": [
      "src/Domain/Services/ImageUploadDomainService.cs"
    ],
    "acceptance": "dotnet test --filter FullyQualifiedName~RotateUploadImageAsync",
    "notes": "Common GuardedImageDecoder 的调用位于此方法；注意 OSS 下载失败时的日志记录。"
  },
  {
    "id": "T10",
    "depends_on": ["T03", "T05"],
    "action": "审查 CheckImagesExistAsync：确认它调用 GetByHashesAndStudentIdAsync，并按输入顺序以 ImageIndex=i 的结构返回；不存在项返回 Exists=false / UploadRecordId=Guid.Empty / CreatedAt=DateTimeOffset.MinValue。",
    "files": [
      "src/Domain/Services/ImageUploadDomainService.cs",
      "src/Database/Repositories/ImageFingerprintRepository.cs"
    ],
    "acceptance": "dotnet test --filter FullyQualifiedName~CheckImagesExistAsync",
    "notes": "需要为'输入包含重复 hash'的场景断言每项索引独立返回。"
  },
  {
    "id": "T11",
    "depends_on": ["T04"],
    "action": "数据库集成验证：在测试容器 / InMemory 提供的 StudentDbContext 中执行 GetByHashesAndStudentIdAsync、AddRangeAsync、RemoveBy* 路径，确认 (hash, student_id) 索引命中；执行原始 SQL 查询确认索引存在于迁移后的表结构。",
    "files": [
      "src/Database/Migrations/20260503023934_AddImageUploadTables.cs",
      "src/Database/StudentDbContext.cs"
    ],
    "acceptance": "dotnet test --filter FullyQualifiedName~ImageFingerprintIntegrationTests",
    "notes": "建议使用 Testcontainers.PostgreSql 以获得真实行为；InMemory 无法验证外键/唯一约束。"
  },
  {
    "id": "T12",
    "depends_on": ["T01", "T02", "T03", "T04", "T05", "T06", "T07", "T08", "T09", "T10", "T11"],
    "action": "运行一次完整的回归测试：对 ImageFingerprint 相关测试命名空间执行 dotnet test 并确保全部通过，代码覆盖率分支 ≥ 80%。",
    "files": [
      "tests/**/*Fingerprint*.cs",
      "tests/**/*ImageUpload*.cs"
    ],
    "acceptance": "dotnet test --collect:\"XPlat Code Coverage\" --filter 'FullyQualifiedName~ImageFingerprint|FullyQualifiedName~ImageUpload'",
    "notes": "若覆盖率未达标，需要在 05-TESTS.md 中补齐对应场景并再次运行。"
  }
]
```

## 命令速查

在 `src/services/ruoyu.student/` 目录下执行：

```bash
# 构建
dotnet build --no-restore Ruoyu.Study.sln

# 按命名空间筛选运行（推荐）
dotnet test --filter "FullyQualifiedName~ImageFingerprint"

# 按具体方法筛选
dotnet test --filter "FullyQualifiedName~CheckImagesExistAsync"

# 带覆盖率
dotnet test --collect:"XPlat Code Coverage" \
            --filter "FullyQualifiedName~ImageFingerprint|FullyQualifiedName~ImageUpload"
```

## 任务依赖图

```
T01 ─┐
T02 ─┬─ T03 ─┬─ T10 ─┐
T04 ─┤        └─ T11 ─┴─ T12
T05 ─┬─ T06 ─┘
T07 ─┤
T08 ─┤
T09 ─┘
```
