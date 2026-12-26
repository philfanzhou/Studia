using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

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
    public async Task LinkUserAsync_WhenProfileExists_ShouldCreateLink()
    {
        var studentId = Guid.NewGuid();
        var userId = "user123";
        var profile = new StudentProfileModel { Id = studentId, Name = "Test" };
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync(profile);
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(false);
        _mockMappingRepo.Setup(r => r.AddAsync(It.IsAny<StudentUserMappingModel>())).Returns(Task.CompletedTask);
        _mockUnitOfWork.Setup(u => u.SaveChangesAsync()).Returns(Task.FromResult(0));

        var result = await _service.LinkUserAsync(studentId, userId);

        Assert.True(result);
        _mockMappingRepo.Verify(r => r.AddAsync(It.Is<StudentUserMappingModel>(
            m => m.StudentId == studentId && m.UserId == userId)), Times.Once);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task LinkUserAsync_WhenAlreadyLinked_ShouldReturnTrueWithoutDuplicating()
    {
        var studentId = Guid.NewGuid();
        var userId = "user123";
        var profile = new StudentProfileModel { Id = studentId, Name = "Test" };
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync(profile);
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(true);
        _mockUnitOfWork.Setup(u => u.SaveChangesAsync()).Returns(Task.FromResult(0));

        var result = await _service.LinkUserAsync(studentId, userId);

        Assert.True(result);
        _mockMappingRepo.Verify(r => r.AddAsync(It.IsAny<StudentUserMappingModel>()), Times.Never);
    }

    [Fact]
    public async Task LinkUserAsync_WhenProfileNotFound_ShouldReturnFalse()
    {
        var studentId = Guid.NewGuid();
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync((StudentProfileModel?)null);

        var result = await _service.LinkUserAsync(studentId, "user123");

        Assert.False(result);
        _mockMappingRepo.Verify(r => r.AddAsync(It.IsAny<StudentUserMappingModel>()), Times.Never);
    }

    [Fact]
    public async Task UnlinkUserAsync_WhenMultipleUsersLinked_ShouldUnlinkSuccessfully()
    {
        var studentId = Guid.NewGuid();
        var userId = "user123";
        var profile = new StudentProfileModel { Id = studentId, Name = "Test" };
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync(profile);
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(true);
        _mockMappingRepo.Setup(r => r.CountByStudentIdAsync(studentId)).ReturnsAsync(3);
        _mockMappingRepo.Setup(r => r.DeleteAsync(studentId, userId)).Returns(Task.FromResult(true));
        _mockUnitOfWork.Setup(u => u.SaveChangesAsync()).Returns(Task.FromResult(0));

        var result = await _service.UnlinkUserAsync(studentId, userId);

        Assert.True(result);
        _mockMappingRepo.Verify(r => r.DeleteAsync(studentId, userId), Times.Once);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task UnlinkUserAsync_WhenLastUserLinked_ShouldReturnFalse()
    {
        var studentId = Guid.NewGuid();
        var userId = "user123";
        var profile = new StudentProfileModel { Id = studentId, Name = "Test" };
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync(profile);
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(true);
        _mockMappingRepo.Setup(r => r.CountByStudentIdAsync(studentId)).ReturnsAsync(1);

        var result = await _service.UnlinkUserAsync(studentId, userId);

        Assert.False(result);
        _mockMappingRepo.Verify(r => r.DeleteAsync(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task UnlinkUserAsync_WhenMappingNotFound_ShouldReturnFalse()
    {
        var studentId = Guid.NewGuid();
        var userId = "user123";
        var profile = new StudentProfileModel { Id = studentId, Name = "Test" };
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync(profile);
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(false);

        var result = await _service.UnlinkUserAsync(studentId, userId);

        Assert.False(result);
    }

    [Fact]
    public async Task UnlinkUserAsync_WhenProfileNotFound_ShouldReturnFalse()
    {
        var studentId = Guid.NewGuid();
        _mockProfileRepo.Setup(r => r.GetByIdAsync(studentId)).ReturnsAsync((StudentProfileModel?)null);

        var result = await _service.UnlinkUserAsync(studentId, "user123");

        Assert.False(result);
    }

    [Fact]
    public async Task GetUserIdsByStudentIdAsync_ShouldReturnUserIds()
    {
        var studentId = Guid.NewGuid();
        var mappings = new List<StudentUserMappingModel>
        {
            new StudentUserMappingModel { StudentId = studentId, UserId = "user1" },
            new StudentUserMappingModel { StudentId = studentId, UserId = "user2" },
            new StudentUserMappingModel { StudentId = studentId, UserId = "user3" }
        };
        _mockMappingRepo.Setup(r => r.GetByStudentIdAsync(studentId)).ReturnsAsync(mappings);

        var result = await _service.GetUserIdsByStudentIdAsync(studentId);

        Assert.Equal(3, result.Count);
        Assert.Contains("user1", result);
        Assert.Contains("user2", result);
        Assert.Contains("user3", result);
    }

    [Fact]
    public async Task GetStudentsByUserIdAsync_ShouldReturnProfiles()
    {
        var userId = "user123";
        var studentId1 = Guid.NewGuid();
        var studentId2 = Guid.NewGuid();

        _mockMappingRepo.Setup(r => r.GetProfilesByUserIdAsync(userId)).ReturnsAsync([
            new StudentProfileModel { Id = studentId1, Name = "Student1", IsDefault = true, UserIds = [userId] },
            new StudentProfileModel { Id = studentId2, Name = "Student2", UserIds = [userId] }
        ]);

        var result = await _service.GetStudentsByUserIdAsync(userId);

        Assert.Equal(2, result.Count);
        var first = result.First(m => m.Id == studentId1);
        Assert.True(first.IsDefault);
        var second = result.First(m => m.Id == studentId2);
        Assert.False(second.IsDefault);
        _mockProfileRepo.VerifyNoOtherCalls();
        _mockMappingRepo.Verify(r => r.GetProfilesByUserIdAsync(userId), Times.Once);
        _mockMappingRepo.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SetDefaultStudentAsync_WhenMappingExists_ShouldSetDefault()
    {
        var studentId = Guid.NewGuid();
        var userId = "user123";
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(true);
        _mockMappingRepo.Setup(r => r.ClearDefaultByUserIdAsync(userId)).Returns(Task.CompletedTask);
        _mockMappingRepo.Setup(r => r.SetDefaultAsync(studentId, userId)).Returns(Task.CompletedTask);
        _mockUnitOfWork.Setup(u => u.SaveChangesAsync()).Returns(Task.FromResult(0));

        var result = await _service.SetDefaultStudentAsync(studentId, userId);

        Assert.True(result);
        _mockMappingRepo.Verify(r => r.ClearDefaultByUserIdAsync(userId), Times.Once);
        _mockMappingRepo.Verify(r => r.SetDefaultAsync(studentId, userId), Times.Once);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task SetDefaultStudentAsync_WhenMappingNotFound_ShouldReturnFalse()
    {
        var studentId = Guid.NewGuid();
        var userId = "user123";
        _mockMappingRepo.Setup(r => r.ExistsAsync(studentId, userId)).ReturnsAsync(false);

        var result = await _service.SetDefaultStudentAsync(studentId, userId);

        Assert.False(result);
        _mockMappingRepo.Verify(r => r.ClearDefaultByUserIdAsync(It.IsAny<string>()), Times.Never);
        _mockMappingRepo.Verify(r => r.SetDefaultAsync(It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);
    }
}
