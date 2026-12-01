# OssObjectDelete — 测试计划 (TESTS)

> 测试工具：**xUnit + Moq**
> 目标：对 `DeleteOssObject` gRPC 方法达成 100% 分支覆盖。

---

## 1. 单元测试

### 1.1 针对 `DeleteOssObject`（使用 Moq 替换依赖）

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-01 | 正常删除（指纹存在） | mock `RemoveByOssPathAsync` 正常；mock `DeleteAsync` 返回 true | `DeleteOssObject(request { ObjectPath="mistakes/img.jpg" })` | `RemoveByOssPathAsync` 被调用；`SaveChangesAsync` 被调用；`DeleteAsync` 被调用；返回 `Success=true` | REQ-DEL-01, REQ-DEL-02 |
| UT-02 | 指纹清理失败不阻塞 | mock `RemoveByOssPathAsync` 抛 `InvalidOperationException`；mock `DeleteAsync` 返回 true | `DeleteOssObject(request { ObjectPath="mistakes/img.jpg" })` | `DeleteAsync` 仍被调用；返回 `Success=true` | REQ-DEL-03 |
| UT-03 | 空路径 | `ObjectPath=""` | `DeleteOssObject` | 抛 `RpcException(InvalidArgument, "object_path is required")` | REQ-DEL-04 |
| UT-04 | OSS 删除返回 false | mock `DeleteAsync` 返回 false | `DeleteOssObject(request { ObjectPath="mistakes/img.jpg" })` | 返回 `Success=false, ErrorMessage="Failed to delete object"` | REQ-DEL-06 |
| UT-05 | OSS 删除抛异常 | mock `DeleteAsync` 抛 `IOException` | `DeleteOssObject` | 异常冒泡 | N/A |
| UT-06 | 无指纹关联的对象 | mock `RemoveByOssPathAsync` 正常（无记录被删除）；mock `DeleteAsync` 返回 true | `DeleteOssObject` | `DeleteAsync` 被调用；返回 `Success=true` | REQ-DEL-01 |

---

## 2. 集成测试

| # | 场景 | Setup | Action | Assertion | 验证 SPEC |
|---|------|-------|--------|-----------|-----------|
| IT-01 | 删除后指纹被清理 | 构造 StudentDbContext + LocalFileOssService，预置指纹记录 | `DeleteOssObject` | `image_fingerprint` 中该 `oss_path` 的记录数为 0 | REQ-DEL-01, REQ-DEL-02 |
| IT-02 | 删除后 OSS 文件消失 | 预置 OSS 文件 | `DeleteOssObject` | 文件不再存在于 OSS | REQ-DEL-01 |

---

## 3. 边界与异常测试

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| EX-01 | SaveChangesAsync 抛异常 | mock `SaveChangesAsync` 抛 `DbUpdateException` | `DeleteOssObject` | 指纹清理异常被捕获，OSS 删除仍执行 | REQ-DEL-03 |
| EX-02 | 对象路径含特殊字符 | `ObjectPath="mistakes/中文 文件.jpg"` | `DeleteOssObject` | 路径原样传递给 `DeleteAsync` | N/A |
| EX-03 | 路径仅含空格 | `ObjectPath="   "` | `DeleteOssObject` | 抛 `RpcException(InvalidArgument)` | REQ-DEL-04 |

---

## 4. 每个测试与 SPEC 的引用汇总

| 测试编号 | 引用的 SPEC 条目 |
|----------|-------------------|
| UT-01 ~ UT-06 | REQ-DEL-01 ~ 06 |
| IT-01 ~ IT-02 | REQ-DEL-01, REQ-DEL-02 |
| EX-01 ~ EX-03 | REQ-DEL-03, REQ-DEL-04 |

---

## 5. xUnit + Moq 推荐骨架

```csharp
// tests/Unit/OssManagement/OssObjectDeleteTests.cs
public class OssObjectDeleteTests
{
    private readonly Mock<IImageFingerprintRepository> _fingerprintRepo;
    private readonly Mock<IOssService> _ossService;
    private readonly Mock<IUnitOfWork> _unitOfWork;
    private readonly StudentManagementGrpcServiceImpl _sut;

    public OssObjectDeleteTests()
    {
        _fingerprintRepo = new Mock<IImageFingerprintRepository>();
        _ossService = new Mock<IOssService>();
        _unitOfWork = new Mock<IUnitOfWork>();
        // 初始化其他 mock 和 _sut
    }

    [Fact]
    public async Task DeleteOssObject_FingerprintCleanupFails_StillDeletesOssObject()
    {
        // Given
        _fingerprintRepo.Setup(r => r.RemoveByOssPathAsync("mistakes/img.jpg"))
                        .ThrowsAsync(new InvalidOperationException("DB error"));
        _ossService.Setup(s => s.DeleteAsync("mistakes/img.jpg"))
                   .ReturnsAsync(true);

        // When
        var request = new DeleteOssObjectRequest { ObjectPath = "mistakes/img.jpg" };
        var response = await _sut.DeleteOssObject(request, MockServerCallContext());

        // Then
        Assert.True(response.Success);
        _ossService.Verify(s => s.DeleteAsync("mistakes/img.jpg"), Times.Once);
    }

    [Fact]
    public async Task DeleteOssObject_EmptyPath_ThrowsInvalidArgument()
    {
        // Given
        var request = new DeleteOssObjectRequest { ObjectPath = "" };

        // When / Then
        await Assert.ThrowsAsync<RpcException>(() =>
            _sut.DeleteOssObject(request, MockServerCallContext()));
    }
}
```

---

## 6. 运行命令

```bash
cd src/services/ruoyu.student

# 单元测试
dotnet test --filter "FullyQualifiedName~OssObjectDelete"

# 集成测试
dotnet test --filter "FullyQualifiedName~OssObjectDeleteIntegrationTests"
```
