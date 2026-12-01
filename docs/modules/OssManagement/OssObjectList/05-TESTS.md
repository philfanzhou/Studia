# OssObjectList — 测试计划 (TESTS)

> 测试工具：**xUnit + Moq**
> 目标：对 `ListOssObjects` gRPC 方法达成 100% 分支覆盖。

---

## 1. 单元测试

### 1.1 针对 `ListOssObjects`（使用 Moq 替换 IOssService）

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-01 | 正常列出 Mistakes 桶对象 | mock `ListObjectsWithBucketAsync(Mistakes)` 返回 3 个 `OssObjectInfo` | `ListOssObjects(request { Bucket=Mistakes })` | 返回 `Objects` 列表 Count == 3；每项 `ObjectPath` / `Size` 与 mock 数据一致 | REQ-LIST-01, REQ-LIST-02 |
| UT-02 | 空桶返回空列表 | mock 返回空列表 | `ListOssObjects(request { Bucket=Questions })` | 返回 `Objects` 列表为空 | REQ-LIST-01 |
| UT-03 | LastModified 为 null 映射为 0 | mock 返回对象 `LastModified=null` | `ListOssObjects` | 对应 `OssObjectInfo.LastModified == 0` | REQ-LIST-03 |
| UT-04 | LastModified 有值映射为 Unix 秒 | mock 返回对象 `LastModified=2024-01-01T00:00:00Z` | `ListOssObjects` | 对应 `LastModified` 等于 `new DateTimeOffset(2024,1,1,0,0,0,TimeSpan.Zero).ToUnixTimeSeconds()` | REQ-LIST-02 |
| UT-05 | 任意桶类型直接透传 | mock `ListObjectsWithBucketAsync(Uploads)` 返回对象列表 | `ListOssObjects(request { Bucket=Uploads })` | 返回 mock 数据，不做额外校验 | REQ-LIST-04 |
| UT-06 | IOssService 抛出异常 | mock `ListObjectsWithBucketAsync` 抛 `IOException` | `ListOssObjects` | 异常冒泡 | N/A |

---

## 2. 集成测试

| # | 场景 | Setup | Action | Assertion | 验证 SPEC |
|---|------|-------|--------|-----------|-----------|
| IT-01 | 使用 LocalFileOssService 列出对象 | 配置 `USE_LOCAL_OSS=1`，预置文件 | `ListOssObjects(request { Bucket=Mistakes })` | 返回预置文件的对象信息 | REQ-LIST-01 |

---

## 3. 边界与异常测试

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| EX-01 | 大量对象（>1000） | mock 返回 1000+ 个对象 | `ListOssObjects` | 全部正确映射，无截断 | REQ-LIST-01 |
| EX-02 | 对象路径含特殊字符 | mock 返回路径含中文/空格 | `ListOssObjects` | 路径原样返回 | REQ-LIST-02 |

---

## 4. 每个测试与 SPEC 的引用汇总

| 测试编号 | 引用的 SPEC 条目 |
|----------|-------------------|
| UT-01 ~ UT-06 | REQ-LIST-01 ~ 05 |
| IT-01 | REQ-LIST-01 |
| EX-01 ~ EX-02 | REQ-LIST-01, REQ-LIST-02 |

---

## 5. xUnit + Moq 推荐骨架

```csharp
// tests/Unit/OssManagement/OssObjectListTests.cs
public class OssObjectListTests
{
    private readonly Mock<IOssService> _ossService;
    private readonly StudentManagementGrpcServiceImpl _sut;

    public OssObjectListTests()
    {
        _ossService = new Mock<IOssService>();
        // 初始化其他 mock 和 _sut
    }

    [Fact]
    public async Task ListOssObjects_MistakesBucket_ReturnsMappedObjects()
    {
        // Given
        var mockObjects = new List<Common.Oss.OssObjectInfo>
        {
            new() { ObjectPath = "mistakes/img1.jpg", Size = 1024, LastModified = DateTimeOffset.UtcNow },
            new() { ObjectPath = "mistakes/img2.jpg", Size = 2048, LastModified = null },
        };
        _ossService.Setup(s => s.ListObjectsWithBucketAsync(Common.Oss.OssBucket.Mistakes, null))
                   .ReturnsAsync(mockObjects);

        // When
        var request = new ListOssObjectsRequest { Bucket = OssBucket.Mistakes };
        var response = await _sut.ListOssObjects(request, MockServerCallContext());

        // Then
        Assert.Equal(2, response.Objects.Count);
        Assert.Equal("mistakes/img1.jpg", response.Objects[0].ObjectPath);
        Assert.Equal(1024, response.Objects[0].Size);
        Assert.True(response.Objects[0].LastModified > 0);
        Assert.Equal(0, response.Objects[1].LastModified);
    }
}
```

---

## 6. 运行命令

```bash
cd src/services/ruoyu.student

# 单元测试
dotnet test --filter "FullyQualifiedName~OssObjectList"

# 集成测试
dotnet test --filter "FullyQualifiedName~OssObjectListIntegrationTests"
```
