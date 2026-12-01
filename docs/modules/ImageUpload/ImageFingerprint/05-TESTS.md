# ImageFingerprint — 测试计划 (TESTS)

> 测试工具：**xUnit + Moq**  
> 目标：对 ImageFingerprint 相关代码路径达成 ≥ 80% 分支覆盖，对 `IImageFingerprintRepository` 的 6 个方法实现 100% 覆盖。

---

## 1. 单元测试

### 1.1 针对 `ComputeSha256Hash`（通过公开方法间接覆盖）

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-01 | 空字节数组 | `byte[] { }` | 调用公开路径使其内部调用 `ComputeSha256Hash` | 返回 `"e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"` | REQ-HASH-04 |
| UT-02 | 已知字节产生已知 hash | `byte[] { 0x01, 0x02, 0x03 }` | 同 UT-01 | 返回值等于 `BitConverter.ToString(SHA256.HashData(buf)).Replace("-","").ToLowerInvariant()` | REQ-HASH-01, REQ-HASH-02 |
| UT-03 | 不同字节不同 hash | `bufA = new byte[1024]; bufB = new byte[1024]; bufB[0] = 1` | 分别调用 | 两个 hash 字符串不相等 | REQ-HASH-03 |
| UT-04 | 两次调用幂等 | 任意固定 `byte[]` | 连续两次调用 | 返回值 `==` 相等；长度为 64，全部字符 ∈ `[0-9a-f]` | REQ-HASH-01, REQ-HASH-02 |
| UT-05 | `null` 输入抛异常 | `byte[]? buf = null` | 底层直接传 `SHA256.HashData(null)` | 抛 `ArgumentNullException`（由调用方 `try/catch` 处理） | REQ-HASH-05 |

### 1.2 针对 `ImageFingerprintRepository`（使用 Moq + 可选 InMemory）

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-11 | `AddRangeAsync` 写入条数一致 | 3 条 `ImageFingerprintModel`（studentId 不同、hash 不同） | `await repo.AddRangeAsync(models)` | mock `StudentDbContext` 上收到 `AddRangeAsync` 调用，入参 Count == 3 | REQ-REPO-01 |
| UT-12 | `GetByHashesAndStudentIdAsync` 跨学生隔离 | 已有学生 "A" 的 hash="h1" 记录 | 查询学生 "B" + hashes=["h1"] | 返回空列表 | REQ-REPO-03 |
| UT-13 | `GetByHashesAndStudentIdAsync` 批量命中 | 预置 3 条记录（hash ∈ {"h1","h2","h3"}, studentId="S"） | 查询 hashes=["h1","h3","hUnknown"] | 返回 Count == 2，且返回 hash 集合 == {"h1","h3"} | REQ-REPO-02 |
| UT-14 | `RemoveByUploadRecordIdAsync` 删除全部关联 | 某 `uploadRecordId` 下存在 5 条指纹 | `await repo.RemoveByUploadRecordIdAsync(id)` | mock 上 `RemoveRange` 被调用，入参 Count == 5 | REQ-REPO-04 |
| UT-15 | `RemoveByOssPathAsync` 按路径删除 | 2 条同 `ossPath="uploads/x.jpg"` 的记录（例如跨历史迁移场景） | `await repo.RemoveByOssPathAsync("uploads/x.jpg")` | 两条记录被移除 | REQ-REPO-05 |
| UT-16 | `ExistsByOssPathAsync` 真/假 | 存在/不存在某 `ossPath` | 调用 | 返回 `true` / `false` 与预置一致 | REQ-REPO-06 |
| UT-17 | `GetAllOssPathsAsync` 去重返回 | 5 条记录（其中 2 条 `ossPath` 相同） | 调用 | 返回 Count == 4，且各路径唯一 | REQ-REPO-07 |

### 1.3 针对 `ImageUploadDomainService` 公开入口（使用 Moq 替换所有依赖）

#### UT-21 ~ UT-30：上传路径去重

> 注：UT-21、UT-22、UT-23、UT-26、UT-29 针对已随 gRPC 下线移除的字节入口 `UploadImagesAsync`；同批与跨批去重由 UT-24、UT-25 及 `UploadImagesFromStagingAsync_*` 用例覆盖。

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-21 | 同批上传内部重复 | 构造 `[imgA, imgA]`（相同字节）；mock 仓储返回空历史 | `UploadImagesAsync(record, images)` | `result.Success == false`；`result.Duplicates[0].ImageIndex == 1`；`AddRangeAsync` **未**被调用；`SafeDeleteOssFilesAsync` 对已上传文件调用 | REQ-UPLOAD-01 |
| UT-22 | 跨批重复（历史已存在） | mock `GetByHashesAndStudentIdAsync` 返回含 hash="hA" 的一条记录 | `UploadImagesAsync(record, images=[imgA_bytes])` | `result.Success == false`；`Duplicates[0].UploadRecordId == mockRecordId` | REQ-UPLOAD-04 |
| UT-23 | 正常上传无重复 | mock 仓储返回空列表；`IOssService.UploadAsync` 返回合法路径 | `UploadImagesAsync` | `result.Success == true`；`AddRangeAsync` 入参 Count == images.Count；每条指纹 `StudentId` / `UploadRecordId` / `ImageIndex` 与 record 一致 | REQ-UPLOAD-06 |
| UT-24 | `UploadImagesFromStagingAsync` 同批重复 | staging 路径下两张相同图片；mock `IOssService.DownloadAsync` 返回相同 stream | 调用 | `Success == false`；`SafeDeleteOssFilesAsync` 对 staging 文件被调用 | REQ-UPLOAD-02 |
| UT-25 | `AppendImagesToRecordAsync` 跨批重复 | 历史已有 hash="hA"；本次 staging 下图片 hash="hA" | 调用 | `Success == false`；`SafeDeleteOssFilesAsync` 对 staging 文件被调用；`AddRangeAsync` **未**被调用 | REQ-UPLOAD-03 |
| UT-26 | OSS 异常回滚 | `IOssService.UploadAsync` 第 2 张图抛 `IOException` | `UploadImagesAsync` | 异常冒泡；`SafeDeleteOssFilesAsync` 对第 1 张图的路径被调用 | REQ-UPLOAD-05 |
| UT-27 | 上传成功后指纹字段校验 | 构造 3 张图 | 调用成功 | 第 `i` 条指纹的 `ImageIndex == i`；`OssPath` 等于 `imagePaths[i]`；`CreatedAt` 在调用前后 5s 内 | REQ-UPLOAD-06 |
| UT-28 | 不同学生上传同一张图片应互不干扰 | 学生 "A" 已上传 imgX；学生 "B" 首次上传 imgX | 学生 "B" 调用 | `Success == true`；学生 "B" 自己的指纹被写入；学生 "A" 的指纹不受影响 | REQ-DB-02 语义 |
| UT-29 | 上传空图片列表走"非指纹路径" | `images = null` 或 Count == 0 | `UploadImagesAsync` | `AddRangeAsync` **未**被调用；`Success == true` | N/A（非核心路径，作为守护） |
| UT-30 | CreateReturnedRecordAsync 生成指纹 | 图片列表 2 张，OSS 正常下载字节；hash 计算成功 | `CreateReturnedRecordAsync(studentId, paths, comments)` | `AddRangeAsync` 被调用，Count == 2 | REQ-UPLOAD-06 |

#### UT-31 ~ UT-40：删除 / 旋转路径

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-31 | `DeleteUploadRecordAsync` 级联 SET NULL | 存在 record.Id 下 3 条指纹 | `DeleteUploadRecordAsync(id, studentId)` | `RemoveByUploadRecordIdAsync(id)` **未被调用**（由数据库外键 ON DELETE SET NULL 处理）；`DeleteAsync(id)` 被调用；`SaveChangesAsync` 被调用一次；OSS 文件被 `SafeDeleteOssFilesAsync` 删除 | REQ-DELETE-01 |
| UT-32 | `DeleteUploadRecordAsync` 状态为 Processing 时拒绝 | record.Status = Processing | 调用 | 返回 false；`RemoveByUploadRecordIdAsync` **未**被调用 | N/A |
| UT-33 | `DeleteUploadRecordAfterReviewAsync` 仍有图片时保留 | record.ImagePaths.Count = 2 | 调用 | 返回 false；不删除指纹 | N/A |
| UT-34 | `RemoveImagesFromRecordAsync` 移除部分图片 | record.ImagePaths = [pA,pB,pC]，移除 [pB] | 调用 `RemoveImagesFromRecordAsync(id, sid, [pB])` | `RemoveByOssPathAsync("pB")` 被调用；`RemoveByUploadRecordIdAsync` **未**被调用；返回 `RemainingImageCount == 2` | REQ-DELETE-02 |
| UT-35 | `RemoveImagesFromRecordAsync` 移除最后一张 | record.ImagePaths = [pA]，移除 [pA] | 调用 | `RemoveByUploadRecordIdAsync(id)` 被调用；`DeleteAsync(id)` 被调用；`RecordDeleted == true` | REQ-DELETE-02 |
| UT-36 | `RemoveImageFromRecordAsync` 按索引删除中间一张 | 3 张图，删除 index=1 | 调用 | `RemoveByOssPathAsync(paths[1])` 被调用；返回 `RemainingImageCount == 2` | REQ-DELETE-03 |
| UT-37 | `RemoveImageFromRecordAsync` 越界索引 | 2 张图，index=5 | 调用 | `Success == false`；`Message` 非空；仓储未被调用 | REQ-DELETE-03 |
| UT-38 | `RotateUploadImageAsync` 旋转合法角度 | 单张图；mock Common GuardedImageDecoder 旋转后 bytes 与原 bytes 不同 | `RotateUploadImageAsync(id, sid, 0, 90)` | `RemoveByOssPathAsync(oldPath)` 被调用；`AddRangeAsync` 被调用且新 hash != 旧 hash；`UpdateAsync(record)` 被调用 | REQ-DELETE-04 |
| UT-39 | `RotateUploadImageAsync` 非法角度 | rotation=45 | 调用 | 返回 false；无仓储调用 | REQ-DELETE-04 |
| UT-40 | `RotateUploadImageAsync` OSS 下载失败 | `IOssService.DownloadAsync` 抛 | 调用 | 返回 false；`logger.LogError` 被调用；指纹未变更 | N/A |

#### UT-41 ~ UT-45：预检与辅助

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-41 | `CheckImagesExistAsync` 混合存在与不存在 | mock `GetByHashesAndStudentIdAsync` 返回 hash ∈ {"hA","hC"} | 调用 `CheckImagesExistAsync("S", new[]{"hA","hB","hC"})` | 返回 Count == 3；第 0 项 `Exists=true`；第 1 项 `Exists=false && UploadRecordId==Guid.Empty`；第 2 项 `Exists=true` | REQ-CHECK-01 ~ 04 |
| UT-42 | `CheckImagesExistAsync` 输入含重复 hash | 同上 | 调用 `CheckImagesExistAsync("S", new[]{"hA","hA"})` | 两项 `ImageIndex == 0 / 1`，均 `Exists=true` | REQ-CHECK-02 |
| UT-43 | `CheckImagesExistAsync` 跨学生隔离 | hash="hA" 属于学生 "A" | 调用学生 "B" + hashes=["hA"] | 返回 `Exists=false` | REQ-CHECK-04 |
| UT-44 | `CheckImagesExistAsync` 空列表 | `hashes` 为空 | 调用 | 返回空列表 | REQ-CHECK-01 |
| UT-45 | `CheckImagesExistAsync` 时间字段默认值 | 不存在项 | 调用 | `CreatedAt == DateTimeOffset.MinValue` | REQ-CHECK-04 |

#### UT-46 ~ UT-49：client_hashes 透传（性能优化通道）

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-46 | `UploadImagesFromStagingAsync` 传入匹配 clientHashes 跳过 OSS 下载 | mock `IOssService.DownloadAsync` 已设置；`clientHashes` 数量与 `stagingPaths` 一致且非空 | 调用 `UploadImagesFromStagingAsync(record, stagingPaths, clientHashes)` | `Success == true`；`IOssService.DownloadAsync` **未被调用**；指纹写入的 `Hash` 等于 `clientHashes[i]` | REQ-CLIENTHASH-02 |
| UT-47 | `UploadImagesFromStagingAsync` 不传 clientHashes 回退下载 | `clientHashes == null`；mock `DownloadAsync` 返回已知字节 | 调用 `UploadImagesFromStagingAsync(record, stagingPaths, null)` | `Success == true`；`DownloadAsync` 每条路径被调用一次；指纹 Hash == 本地 `ComputeSha256Hash` 结果 | REQ-CLIENTHASH-03 |
| UT-48 | `AppendImagesToRecordAsync` 传入匹配 clientHashes 跳过 OSS 下载 | 已存在一条 record；`clientHashes` 与 `stagingPaths` 数量一致 | 调用 `AppendImagesToRecordAsync(recordId, sid, stagingPaths, clientHashes)` | `Success == true`；`DownloadAsync` **未被调用** | REQ-CLIENTHASH-02 |
| UT-49 | `UploadImagesFromStagingAsync` 传入含重复的 clientHashes 触发同批去重 | `clientHashes = ["hA","hA"]`，`stagingPaths` 两条 | 调用 | `Success == false`；`Duplicates[0].ImageIndex == 1`；`DownloadAsync` **未被调用**；`AddRangeAsync` 未被调用 | REQ-CLIENTHASH-02, REQ-UPLOAD-02 |

---

## 2. 集成测试

目标：在真实 `StudentDbContext`（使用 Testcontainers PostgreSQL 或 InMemory 仅用于部分场景）下验证索引、外键与仓储行为。

| # | 场景 | Setup | Action | Assertion | 验证 SPEC |
|---|------|-------|--------|-----------|-----------|
| IT-01 | 写入并查询指纹 | 构造 `StudentDbContext`（Testcontainers） | `AddRangeAsync` 3 条 → `SaveChangesAsync` → `GetByHashesAndStudentIdAsync` | 返回 3 条；Hash/StudentId 一一匹配 | REQ-REPO-01, REQ-REPO-02 |
| IT-02 | `upload_record_id` 级联删除 | 先写入 record → 写入 3 条指纹 | 直接在 DbContext 上 `Remove(record)` + `SaveChangesAsync` | 3 条指纹自动消失（EF Core Cascade） | REQ-DB-04 |
| IT-03 | `IX_image_fingerprint_hash_student_id` 存在 | 迁移后数据库 | 执行原生 SQL 查询 `pg_indexes`（或 EF Core Model 断言） | 索引存在 | REQ-DB-02 |
| IT-04 | `RemoveByUploadRecordIdAsync` 生效 | 写入 5 条属于某 recordId 的指纹 | 调用后 `SaveChangesAsync` | 再次查询返回 0 条 | REQ-REPO-04 |
| IT-05 | 上传成功 → 指纹条数与图片数一致 | 使用真实 DbContext + mock OSS | 一次上传 4 张不同图 | `image_fingerprint` 表中该 `upload_record_id` 下刚好 4 条；`image_index ∈ {0,1,2,3}` | REQ-UPLOAD-06 |
| IT-06 | 跨学生同 hash 共存 | 学生 "A"、"B" 各写一条 hash="h1" | `GetByHashesAndStudentIdAsync(new[]{"h1"}, "A")` | 只返回 1 条；表中总数为 2 | REQ-REPO-02 |

---

## 3. 边界与异常测试

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| EX-01 | `AddRangeAsync(null)` | 传入 `null` 列表 | 调用 | 抛 `ArgumentNullException`（EF Core 默认行为） | N/A |
| EX-02 | `GetByHashesAndStudentIdAsync(hashes=null, "S")` | hashes 为 `null` | 调用 | 抛 `ArgumentNullException` | N/A |
| EX-03 | `GetByHashesAndStudentIdAsync([], "S")` | hashes 为空 | 调用 | 返回空列表，无异常 | N/A |
| EX-04 | `RemoveByUploadRecordIdAsync(Guid.Empty)` | 数据库中无此 id | 调用 | 不抛；`SaveChangesAsync` 不报错 | N/A |
| EX-05 | `RemoveImageFromRecordAsync` 状态为 Processing | record.Status = Processing | 调用 | `Success == false`；`Message` 非空；不删除任何图片 | N/A |
| EX-06 | `RotateUploadImageAsync` 0 度为幂等 | rotation=0 | 调用 | 直接返回 true；**不**更新 `UpdatedAt`，**不**重写指纹 | N/A（实现优化项） |
| EX-07 | `CreateReturnedRecordAsync` OSS 某张下载失败 | 第 1 张下载抛异常 | 调用 | 返回 `Success == false`；对已成功的临时资源不产生回滚指纹；日志记录错误 | N/A |
| EX-08 | `SafeDeleteOssFilesAsync` 静默失败 | `IOssService.DeleteAsync` 抛 | 被调用 | 不抛；`ILogger.LogWarning` 被调用；外层流程正常完成 | N/A |

---

## 4. 每个测试与 SPEC 的引用汇总

| 测试编号 | 引用的 SPEC 条目 |
|----------|-------------------|
| UT-01 ~ UT-05 | REQ-HASH-01 ~ 05 |
| UT-11 ~ UT-17 | REQ-REPO-01 ~ 07 |
| UT-21 ~ UT-30 | REQ-UPLOAD-01 ~ 06 |
| UT-31 ~ UT-40 | REQ-DELETE-01 ~ 04 |
| UT-41 ~ UT-45 | REQ-CHECK-01 ~ 04 |
| UT-46 ~ UT-49 | REQ-CLIENTHASH-01 ~ 05 |
| IT-01 ~ IT-06 | REQ-DB-01 ~ 05, REQ-REPO-*, REQ-UPLOAD-06 |
| EX-01 ~ EX-08 | 边界与异常路径 |

---

## 5. xUnit + Moq 推荐骨架

```csharp
// tests/Unit/ImageUpload/ImageFingerprintRepositoryTests.cs
public class ImageFingerprintRepositoryTests
{
    private readonly Mock<StudentDbContext> _dbContextMock;
    private readonly Mock<DbSet<ImageFingerprintEntity>> _dbSetMock;
    private readonly ImageFingerprintRepository _sut;

    public ImageFingerprintRepositoryTests()
    {
        _dbContextMock = new Mock<StudentDbContext>(new DbContextOptions<StudentDbContext>());
        _dbSetMock     = new Mock<DbSet<ImageFingerprintEntity>>();
        _dbContextMock.Setup(c => c.Set<ImageFingerprintEntity>()).Returns(_dbSetMock.Object);
        _sut = new ImageFingerprintRepository(_dbContextMock.Object);
    }

    [Fact]
    public async Task AddRangeAsync_InvokesEfAddRange_WithSameCount()
    {
        var models = new List<ImageFingerprintModel>
        {
            new() { /* ... */ },
            new() { /* ... */ },
            new() { /* ... */ }
        };
        await _sut.AddRangeAsync(models);
        _dbSetMock.Verify(set => set.AddRangeAsync(
            It.Is<IEnumerable<ImageFingerprintEntity>>(e => e.Count() == 3),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}

// tests/Unit/ImageUpload/ImageUploadDomainServiceFingerprintTests.cs
public class ImageUploadDomainServiceFingerprintTests
{
    private readonly Mock<IImageUploadRecordRepository> _recordRepo;
    private readonly Mock<IImageFingerprintRepository>  _fpRepo;
    private readonly Mock<IUnitOfWork>                  _uow;
    private readonly Mock<Common.Oss.IOssService>       _oss;
    private readonly Mock<IUploadAnalysisQueue>         _queue;
    private readonly Mock<IUploadDispatcher>            _dispatcher;
    private readonly Mock<ILogger<ImageUploadDomainService>> _logger;
    private readonly ImageUploadDomainService           _sut;

    public ImageUploadDomainServiceFingerprintTests()
    {
        // 初始化所有 mock，new 出 _sut
    }

    [Fact]
    public async Task UploadImagesAsync_SameImageTwiceInBatch_ReturnsFailureWithDuplicateIndex()
    {
        // Given
        var sameBytes = new byte[] { 1, 2, 3, 4 };
        _fpRepo.Setup(r => r.GetByHashesAndStudentIdAsync(It.IsAny<List<string>>(), It.IsAny<string>()))
               .ReturnsAsync(new List<ImageFingerprintModel>());

        // When
        var result = await _sut.UploadImagesAsync(
            new ImageUploadRecordModel { StudentId = "S01" },
            new List<byte[]> { sameBytes, sameBytes });

        // Then
        Assert.False(result.Success);
        Assert.Single(result.Duplicates);
        Assert.Equal(1, result.Duplicates[0].ImageIndex);
        _fpRepo.Verify(r => r.AddRangeAsync(It.IsAny<List<ImageFingerprintModel>>()), Times.Never);
    }
}
```

---

## 6. 运行命令

```bash
cd src/services/ruoyu.student

# 单元测试（默认）
dotnet test --filter "FullyQualifiedName~ImageFingerprint"

# 指定某一类
dotnet test --filter "FullyQualifiedName~ImageUploadDomainServiceFingerprintTests"

# 集成测试（若使用 Testcontainers，需要本地 Docker）
dotnet test --filter "FullyQualifiedName~ImageFingerprintIntegrationTests"

# 带覆盖率输出
dotnet test --collect:"XPlat Code Coverage" \
            --filter "FullyQualifiedName~ImageFingerprint|FullyQualifiedName~ImageUpload"
```
