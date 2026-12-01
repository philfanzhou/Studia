# OssPathQuery — 测试计划 (TESTS)

> 测试工具：**xUnit + Moq**
> 目标：对 `GetRegisteredOssPaths` gRPC 方法和 `GetAllOssPathsAsync` 仓储方法达成 100% 覆盖。

---

## 1. 单元测试

### 1.1 针对 `GetRegisteredOssPaths`（使用 Moq 替换 IImageFingerprintRepository）

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-01 | 正常返回已注册路径 | mock `GetAllOssPathsAsync` 返回 ["mistakes/a.jpg", "questions/b.jpg"] | `GetRegisteredOssPaths(Empty)` | 返回 `Paths` 列表包含 2 条路径 | REQ-PATH-01 |
| UT-02 | 空表返回空列表 | mock `GetAllOssPathsAsync` 返回空列表 | `GetRegisteredOssPaths(Empty)` | 返回 `Paths` 列表为空 | REQ-PATH-03 |
| UT-03 | 路径已去重 | mock `GetAllOssPathsAsync` 返回去重后的路径 | `GetRegisteredOssPaths(Empty)` | 无重复路径 | REQ-PATH-02 |
| UT-04 | 仓储抛出异常 | mock `GetAllOssPathsAsync` 抛 `InvalidOperationException` | `GetRegisteredOssPaths(Empty)` | 异常冒泡 | N/A |

### 1.2 针对 `ImageFingerprintRepository.GetAllOssPathsAsync`

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-11 | 多条记录部分路径重复 | 预置 5 条记录（其中 2 条 oss_path 相同） | `GetAllOssPathsAsync()` | 返回 4 条去重路径 | REQ-PATH-02 |
| UT-12 | 空表 | 无记录 | `GetAllOssPathsAsync()` | 返回空列表 | REQ-PATH-03 |

---

## 2. 集成测试

| # | 场景 | Setup | Action | Assertion | 验证 SPEC |
|---|------|-------|--------|-----------|-----------|
| IT-01 | 写入并查询路径 | 构造 StudentDbContext（Testcontainers），写入 3 条指纹（2 条同路径） | `GetAllOssPathsAsync()` | 返回 2 条去重路径 | REQ-PATH-01, REQ-PATH-02 |
| IT-02 | 索引存在 | 迁移后数据库 | 执行原生 SQL 查询 `pg_indexes` | `idx_image_fingerprint_oss_path` 索引存在 | REQ-PATH-05 |

---

## 3. 边界与异常测试

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| EX-01 | 大量路径（>10000） | 预置 10000+ 条指纹记录 | `GetAllOssPathsAsync()` | 返回去重路径列表，耗时 < 200ms | REQ-PATH-05 |
| EX-02 | oss_path 含 null 值 | 预置 1 条 oss_path 为 null 的记录 | `GetAllOssPathsAsync()` | 返回列表包含 null（或被 EF Core 过滤） | N/A |

---

## 4. 每个测试与 SPEC 的引用汇总

| 测试编号 | 引用的 SPEC 条目 |
|----------|-------------------|
| UT-01 ~ UT-04 | REQ-PATH-01 ~ 04 |
| UT-11 ~ UT-12 | REQ-PATH-02, REQ-PATH-03 |
| IT-01 ~ IT-02 | REQ-PATH-01, REQ-PATH-02, REQ-PATH-05 |
| EX-01 ~ EX-02 | REQ-PATH-05 |

---

## 5. xUnit + Moq 推荐骨架

```csharp
// tests/Unit/OssManagement/OssPathQueryTests.cs
public class OssPathQueryTests
{
    private readonly Mock<IImageFingerprintRepository> _fingerprintRepo;
    private readonly StudentManagementGrpcServiceImpl _sut;

    public OssPathQueryTests()
    {
        _fingerprintRepo = new Mock<IImageFingerprintRepository>();
        // 初始化其他 mock 和 _sut
    }

    [Fact]
    public async Task GetRegisteredOssPaths_ReturnsDistinctPaths()
    {
        // Given
        var paths = new List<string> { "mistakes/a.jpg", "questions/b.jpg", "mistakes/c.jpg" };
        _fingerprintRepo.Setup(r => r.GetAllOssPathsAsync())
                        .ReturnsAsync(paths);

        // When
        var response = await _sut.GetRegisteredOssPaths(new Empty(), MockServerCallContext());

        // Then
        Assert.Equal(3, response.Paths.Count);
        Assert.Contains("mistakes/a.jpg", response.Paths);
    }

    [Fact]
    public async Task GetRegisteredOssPaths_EmptyTable_ReturnsEmptyList()
    {
        // Given
        _fingerprintRepo.Setup(r => r.GetAllOssPathsAsync())
                        .ReturnsAsync(new List<string>());

        // When
        var response = await _sut.GetRegisteredOssPaths(new Empty(), MockServerCallContext());

        // Then
        Assert.Empty(response.Paths);
    }
}
```

---

## 6. 运行命令

```bash
cd src/services/ruoyu.student

# 单元测试
dotnet test --filter "FullyQualifiedName~OssPathQuery"

# 集成测试
dotnet test --filter "FullyQualifiedName~OssPathQueryIntegrationTests"
```
