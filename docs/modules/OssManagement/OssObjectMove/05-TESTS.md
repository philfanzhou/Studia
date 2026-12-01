# OssObjectMove — 测试计划 (TESTS)

> 测试工具：**xUnit + Moq**
> 目标：对 `MoveOssObject` gRPC 方法达成 100% 分支覆盖。

---

## 1. 单元测试

### 1.1 针对 `MoveOssObject`（使用 Moq 替换 IOssService）

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| UT-01 | 从 Uploads 移动到 Mistakes | `source_path="uploads/s1/2024/01/img.jpg"`, `dest_bucket=Mistakes` | `MoveOssObject` | `CopyObjectAsync("uploads/s1/2024/01/img.jpg", "mistakes/s1/2024/01/img.jpg")` 被调用；`DeleteAsync("uploads/s1/2024/01/img.jpg")` 被调用；返回 `Success=true, NewPath="mistakes/s1/2024/01/img.jpg"` | REQ-MOVE-01, REQ-MOVE-04, REQ-MOVE-05, REQ-MOVE-08 |
| UT-02 | 从非 Uploads 路径移动到 Questions | `source_path="others/file.dat"`, `dest_bucket=Questions` | `MoveOssObject` | `newPath="questions/others/file.dat"`；`CopyObjectAsync` 和 `DeleteAsync` 被调用 | REQ-MOVE-01, REQ-MOVE-04 |
| UT-03 | 空源路径 | `source_path=""` | `MoveOssObject` | 抛 `RpcException(InvalidArgument, "source_path is required")` | REQ-MOVE-02 |
| UT-04 | Unspecified 目标桶 | `dest_bucket=Unspecified` | `MoveOssObject` | 抛 `RpcException(InvalidArgument, "dest_bucket must be Mistakes or Questions")` | REQ-MOVE-03 |
| UT-05 | Uploads 目标桶 | `dest_bucket=Uploads` | `MoveOssObject` | 抛 `RpcException(InvalidArgument, "dest_bucket must be Mistakes or Questions")` | REQ-MOVE-03 |
| UT-06 | 复制失败 | `CopyObjectAsync` 抛 `IOException` | `MoveOssObject` | 抛 `RpcException(Internal)` 且消息包含 "Failed to copy object"；`DeleteAsync` **未**被调用 | REQ-MOVE-06 |
| UT-07 | 删除源文件失败 | `CopyObjectAsync` 成功，`DeleteAsync` 抛 `IOException` | `MoveOssObject` | 抛 `RpcException(Internal)` 且消息包含 "Object copied but failed to delete source" | REQ-MOVE-07 |
| UT-08 | 源路径 uploads/ 大小写不敏感 | `source_path="Uploads/s1/img.jpg"`, `dest_bucket=Mistakes` | `MoveOssObject` | `newPath="mistakes/s1/img.jpg"`（前缀替换忽略大小写） | REQ-MOVE-04 |

---

## 2. 集成测试

| # | 场景 | Setup | Action | Assertion | 验证 SPEC |
|---|------|-------|--------|-----------|-----------|
| IT-01 | 使用 LocalFileOssService 完整移动 | 配置 `USE_LOCAL_OSS=1`，预置源文件 | `MoveOssObject` | 源文件消失，目标文件存在于新路径 | REQ-MOVE-01, REQ-MOVE-05 |

---

## 3. 边界与异常测试

| # | 场景 | Given | When | Then | 验证 SPEC |
|---|------|-------|------|------|-----------|
| EX-01 | 源路径仅含空格 | `source_path="   "` | `MoveOssObject` | 抛 `RpcException(InvalidArgument)` | REQ-MOVE-02 |
| EX-02 | 源路径含特殊字符 | `source_path="uploads/中文 文件.jpg"` | `MoveOssObject` | 路径原样传递 | REQ-MOVE-01 |
| EX-03 | 目标路径与源路径相同 | `source_path="mistakes/img.jpg"`, `dest_bucket=Mistakes` | `MoveOssObject` | `newPath="mistakes/mistakes/img.jpg"`（添加前缀，非替换） | REQ-MOVE-04 |

---

## 4. 每个测试与 SPEC 的引用汇总

| 测试编号 | 引用的 SPEC 条目 |
|----------|-------------------|
| UT-01 ~ UT-08 | REQ-MOVE-01 ~ 09 |
| IT-01 | REQ-MOVE-01, REQ-MOVE-05 |
| EX-01 ~ EX-03 | REQ-MOVE-02, REQ-MOVE-04 |

---

## 5. xUnit + Moq 推荐骨架

```csharp
// tests/Unit/OssManagement/OssObjectMoveTests.cs
public class OssObjectMoveTests
{
    private readonly Mock<IOssService> _ossService;
    private readonly StudentManagementGrpcServiceImpl _sut;

    public OssObjectMoveTests()
    {
        _ossService = new Mock<IOssService>();
        // 初始化其他 mock 和 _sut
    }

    [Fact]
    public async Task MoveOssObject_FromUploadsToMistakes_ReplacesPrefix()
    {
        // Given
        _ossService.Setup(s => s.CopyObjectAsync(
            "uploads/s1/2024/01/img.jpg",
            "mistakes/s1/2024/01/img.jpg"))
            .Returns(Task.CompletedTask);
        _ossService.Setup(s => s.DeleteAsync("uploads/s1/2024/01/img.jpg"))
                   .ReturnsAsync(true);

        // When
        var request = new MoveOssObjectRequest
        {
            SourcePath = "uploads/s1/2024/01/img.jpg",
            DestBucket = OssBucket.Mistakes
        };
        var response = await _sut.MoveOssObject(request, MockServerCallContext());

        // Then
        Assert.True(response.Success);
        Assert.Equal("mistakes/s1/2024/01/img.jpg", response.NewPath);
    }

    [Fact]
    public async Task MoveOssObject_CopyFails_ThrowsInternalAndDoesNotDelete()
    {
        // Given
        _ossService.Setup(s => s.CopyObjectAsync(It.IsAny<string>(), It.IsAny<string>()))
                   .ThrowsAsync(new IOException("S3 error"));

        // When / Then
        var request = new MoveOssObjectRequest
        {
            SourcePath = "uploads/img.jpg",
            DestBucket = OssBucket.Mistakes
        };
        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            _sut.MoveOssObject(request, MockServerCallContext()));
        Assert.Equal(StatusCode.Internal, ex.StatusCode);
        _ossService.Verify(s => s.DeleteAsync(It.IsAny<string>()), Times.Never);
    }
}
```

---

## 6. 运行命令

```bash
cd src/services/ruoyu.student

# 单元测试
dotnet test --filter "FullyQualifiedName~OssObjectMove"

# 集成测试
dotnet test --filter "FullyQualifiedName~OssObjectMoveIntegrationTests"
```
