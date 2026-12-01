# UserStudentLink — 测试计划 (TESTS)

测试工具：`xUnit + Moq`。外部依赖（`IStudentUserMappingRepository`、`IStudentProfileRepository`、`IUnitOfWork`）全部通过 Moq 替换。

## 单元测试 — Given-When-Then 格式

### UT-01 关联用户到学生（验证 SPEC FR-01）

- **Given**：一个存在的学生（`studentId`）和一个有效的 `userId`。
- **When**：调用 `LinkUserAsync(studentId, userId)`。
- **Then**：返回 `true`；`_mappingRepository.AddAsync` 被调用一次；`_unitOfWork.SaveChangesAsync` 被调用一次。

### UT-02 关联幂等（验证 SPEC FR-02）

- **Given**：`(studentId, userId)` 关联已存在。
- **When**：再次调用 `LinkUserAsync(studentId, userId)`。
- **Then**：返回 `true`；`_mappingRepository.AddAsync` 未被调用；数据库中仅一条记录。

### UT-03 学生不存在时关联（验证 SPEC FR-01）

- **Given**：`studentId` 对应的学生不存在。
- **When**：调用 `LinkUserAsync(studentId, userId)`。
- **Then**：返回 `false`；`_mappingRepository.AddAsync` 未被调用。

### UT-04 解除关联（验证 SPEC FR-03）

- **Given**：学生有 2 个关联用户，要解除其中一个。
- **When**：调用 `UnlinkUserAsync(studentId, userId)`。
- **Then**：返回 `true`；`_mappingRepository.DeleteAsync` 被调用一次；`_unitOfWork.SaveChangesAsync` 被调用一次。

### UT-05 解除最后一个关联被拒绝（验证 SPEC FR-04）

- **Given**：学生仅有 1 个关联用户。
- **When**：调用 `UnlinkUserAsync(studentId, userId)`。
- **Then**：返回 `false`；`_mappingRepository.DeleteAsync` 未被调用；关联记录仍存在。

### UT-06 解除不存在的关联（验证 SPEC FR-03）

- **Given**：`(studentId, userId)` 关联不存在。
- **When**：调用 `UnlinkUserAsync(studentId, userId)`。
- **Then**：返回 `false`；`_mappingRepository.DeleteAsync` 未被调用。

### UT-07 查询学生下的用户ID列表（验证 SPEC FR-05）

- **Given**：学生关联了 3 个用户。
- **When**：调用 `GetUserIdsByStudentIdAsync(studentId)`。
- **Then**：返回包含 3 个 `UserId` 的列表。

### UT-08 查询用户下的学生列表（验证 SPEC FR-06）

- **Given**：用户关联了 2 个学生，每个学生各有多个关联用户。
- **When**：调用 `GetStudentsByUserIdAsync(userId)`。
- **Then**：返回 2 个学生档案；每个档案的 `UserIds` 包含该学生的所有关联用户；`IsDefault` 反映当前映射的默认标记。

### UT-09 设置默认学生（验证 SPEC FR-07）

- **Given**：用户已关联 2 个学生，均未设为默认。
- **When**：调用 `SetDefaultStudentAsync(studentA, userId)`。
- **Then**：返回 `true`；`ClearDefaultByUserIdAsync` 被调用；`SetDefaultAsync(studentA, userId)` 被调用；`SaveChangesAsync` 被调用。

### UT-10 设置默认学生时旧默认被清除（验证 SPEC FR-07）

- **Given**：`(studentA, userId)` 已是默认。
- **When**：调用 `SetDefaultStudentAsync(studentB, userId)`。
- **Then**：返回 `true`；`ClearDefaultByUserIdAsync(userId)` 先被调用清除旧默认；`SetDefaultAsync(studentB, userId)` 设置新默认。

### UT-11 设置默认时关联不存在（验证 SPEC FR-07）

- **Given**：`(studentId, userId)` 关联不存在。
- **When**：调用 `SetDefaultStudentAsync(studentId, userId)`。
- **Then**：返回 `false`；`ClearDefaultByUserIdAsync` 和 `SetDefaultAsync` 均未被调用。

## 边界和异常测试

- EX-01 `userId` 为空字符串 → 由 gRPC 层前置校验拦截，领域服务不处理。
- EX-02 `studentId` 为 `Guid.Empty` → `_profileRepository.GetByIdAsync` 返回 null，`LinkUserAsync` 返回 `false`。
- EX-03 查询无关联学生时 → `GetStudentsByUserIdAsync` 返回空列表。
- EX-04 查询无关联用户时 → `GetUserIdsByStudentIdAsync` 返回空列表。
- EX-05 `SaveChangesAsync` 抛出异常 → 异常向上传播，由上层中间件处理。

## xUnit/Moq 代码骨架

```csharp
using Moq;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Xunit;

namespace Ruoyu.Study.Student.Tests.Services;

public class StudentUserMappingDomainServiceTests
{
    private readonly Mock<IStudentUserMappingRepository> _mockMappingRepo;
    private readonly Mock<IStudentProfileRepository> _mockProfileRepo;
    private readonly Mock<IUnitOfWork> _mockUnitOfWork;
    private readonly StudentUserMappingDomainService _service;

    public StudentUserMappingDomainServiceTests()
    {
        _mockMappingRepo = new Mock<IStudentUserMappingRepository>();
        _mockProfileRepo = new Mock<IStudentProfileRepository>();
        _mockUnitOfWork = new Mock<IUnitOfWork>();
        _service = new StudentUserMappingDomainService(
            _mockMappingRepo.Object,
            _mockProfileRepo.Object,
            _mockUnitOfWork.Object);
    }

    [Fact]
    public async Task LinkUserAsync_WhenStudentExistsAndNotLinked_ShouldReturnTrue()
    {
        // Given
        var studentId = Guid.NewGuid();
        var userId = Guid.NewGuid().ToString();
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync(new StudentProfileModel());
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(false);

        // When
        var result = await _service.LinkUserAsync(studentId, userId);

        // Then
        Assert.True(result);
        _mockMappingRepo.Verify(r => r.AddAsync(It.IsAny<StudentUserMappingModel>()), Times.Once);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task LinkUserAsync_WhenAlreadyExists_ShouldReturnTrueIdempotent()
    {
        // Given
        var studentId = Guid.NewGuid();
        var userId = Guid.NewGuid().ToString();
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync(new StudentProfileModel());
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(true);

        // When
        var result = await _service.LinkUserAsync(studentId, userId);

        // Then
        Assert.True(result);
        _mockMappingRepo.Verify(r => r.AddAsync(It.IsAny<StudentUserMappingModel>()), Times.Never);
    }

    [Fact]
    public async Task LinkUserAsync_WhenStudentNotFound_ShouldReturnFalse()
    {
        // Given
        var studentId = Guid.NewGuid();
        var userId = Guid.NewGuid().ToString();
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync((StudentProfileModel?)null);

        // When
        var result = await _service.LinkUserAsync(studentId, userId);

        // Then
        Assert.False(result);
        _mockMappingRepo.Verify(r => r.AddAsync(It.IsAny<StudentUserMappingModel>()), Times.Never);
    }

    [Fact]
    public async Task UnlinkUserAsync_WhenMultipleMappings_ShouldReturnTrue()
    {
        // Given
        var studentId = Guid.NewGuid();
        var userId = Guid.NewGuid().ToString();
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync(new StudentProfileModel());
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(true);
        _mockMappingRepo.Setup(r => r.CountByStudentIdAsync(studentId)).ReturnsAsync(2);

        // When
        var result = await _service.UnlinkUserAsync(studentId, userId);

        // Then
        Assert.True(result);
        _mockMappingRepo.Verify(r => r.DeleteAsync(studentId, userId), Times.Once);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task UnlinkUserAsync_WhenLastMapping_ShouldReturnFalse()
    {
        // Given
        var studentId = Guid.NewGuid();
        var userId = Guid.NewGuid().ToString();
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync(new StudentProfileModel());
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(true);
        _mockMappingRepo.Setup(r => r.CountByStudentIdAsync(studentId)).ReturnsAsync(1);

        // When
        var result = await _service.UnlinkUserAsync(studentId, userId);

        // Then
        Assert.False(result);
        _mockMappingRepo.Verify(r => r.DeleteAsync(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task SetDefaultStudentAsync_WhenMappingExists_ShouldReturnTrue()
    {
        // Given
        var studentId = Guid.NewGuid();
        var userId = Guid.NewGuid().ToString();
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(true);

        // When
        var result = await _service.SetDefaultStudentAsync(studentId, userId);

        // Then
        Assert.True(result);
        _mockMappingRepo.Verify(r => r.ClearDefaultByUserIdAsync(userId), Times.Once);
        _mockMappingRepo.Verify(r => r.SetDefaultAsync(studentId, userId), Times.Once);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task SetDefaultStudentAsync_WhenMappingNotExists_ShouldReturnFalse()
    {
        // Given
        var studentId = Guid.NewGuid();
        var userId = Guid.NewGuid().ToString();
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(false);

        // When
        var result = await _service.SetDefaultStudentAsync(studentId, userId);

        // Then
        Assert.False(result);
        _mockMappingRepo.Verify(r => r.ClearDefaultByUserIdAsync(It.IsAny<string>()), Times.Never);
        _mockMappingRepo.Verify(r => r.SetDefaultAsync(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }
}
```

## 现有测试映射（到 SPEC 功能要求）

| 测试方法 | 验证 SPEC 项 |
| --- | --- |
| `LinkUserAsync_WhenStudentExistsAndNotLinked_ShouldReturnTrue` | FR-01 |
| `LinkUserAsync_WhenAlreadyExists_ShouldReturnTrueIdempotent` | FR-02 |
| `LinkUserAsync_WhenStudentNotFound_ShouldReturnFalse` | FR-01 |
| `UnlinkUserAsync_WhenMultipleMappings_ShouldReturnTrue` | FR-03 |
| `UnlinkUserAsync_WhenLastMapping_ShouldReturnFalse` | FR-04 |
| `GetUserIdsByStudentIdAsync` | FR-05 |
| `GetStudentsByUserIdAsync` | FR-06 |
| `SetDefaultStudentAsync_WhenMappingExists_ShouldReturnTrue` | FR-07 |
| `SetDefaultStudentAsync_WhenMappingNotExists_ShouldReturnFalse` | FR-07 |
