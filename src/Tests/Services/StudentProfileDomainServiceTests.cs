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

public class StudentProfileDomainServiceTests
{
    private readonly Mock<IStudentProfileRepository> _mockProfileRepo;
    private readonly Mock<IStudentUserMappingRepository> _mockMappingRepo;
    private readonly Mock<IUnitOfWork> _mockUnitOfWork;
    private readonly StudentProfileDomainService _service;

    public StudentProfileDomainServiceTests()
    {
        _mockProfileRepo = new Mock<IStudentProfileRepository>();
        _mockMappingRepo = new Mock<IStudentUserMappingRepository>();
        _mockUnitOfWork = new Mock<IUnitOfWork>();
        _service = new StudentProfileDomainService(
            _mockProfileRepo.Object,
            _mockMappingRepo.Object,
            _mockUnitOfWork.Object);
    }

    [Fact]
    public async Task CreateAsync_WithUserIds_ShouldCreateProfileAndMappings()
    {
        var name = "Test Student";
        var grade = Grade.Middle1;
        var userIds = new List<string> { "user1", "user2" };

        StudentProfileModel? capturedModel = null;
        _mockProfileRepo.Setup(r => r.AddAsync(It.IsAny<StudentProfileModel>()))
            .Callback<StudentProfileModel>(m => capturedModel = m)
            .Returns(Task.CompletedTask);
        _mockMappingRepo.Setup(r => r.AddRangeAsync(It.IsAny<List<StudentUserMappingModel>>()))
            .Returns(Task.CompletedTask);
        _mockUnitOfWork.Setup(u => u.SaveChangesAsync()).Returns(Task.FromResult(0));

        var result = await _service.CreateAsync(name, grade, userIds);

        Assert.NotNull(result);
        Assert.Equal(name, result.Name);
        Assert.Equal(grade, result.Grade);
        Assert.Equal(2, result.UserIds.Count);
        Assert.Contains("user1", result.UserIds);
        Assert.Contains("user2", result.UserIds);
        _mockProfileRepo.Verify(r => r.AddAsync(It.IsAny<StudentProfileModel>()), Times.Once);
        _mockMappingRepo.Verify(r => r.AddRangeAsync(It.Is<List<StudentUserMappingModel>>(
            mappings => mappings.Count == 2 && mappings.All(m => m.UserId != null))), Times.Once);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_WithEmptyUserIds_ShouldCreateProfileWithoutMappings()
    {
        var name = "Test Student";
        var grade = Grade.High1;
        var userIds = new List<string>();

        StudentProfileModel? capturedModel = null;
        _mockProfileRepo.Setup(r => r.AddAsync(It.IsAny<StudentProfileModel>()))
            .Callback<StudentProfileModel>(m => capturedModel = m)
            .Returns(Task.CompletedTask);
        _mockMappingRepo.Setup(r => r.AddRangeAsync(It.IsAny<List<StudentUserMappingModel>>()))
            .Returns(Task.CompletedTask);
        _mockUnitOfWork.Setup(u => u.SaveChangesAsync()).Returns(Task.FromResult(0));

        var result = await _service.CreateAsync(name, grade, userIds);

        Assert.NotNull(result);
        Assert.Equal(name, result.Name);
        _mockProfileRepo.Verify(r => r.AddAsync(It.IsAny<StudentProfileModel>()), Times.Once);
        _mockMappingRepo.Verify(r => r.AddRangeAsync(It.Is<List<StudentUserMappingModel>>(
            mappings => mappings.Count == 0)), Times.Once);
    }

    [Fact]
    public async Task UpdateAsync_WhenProfileExists_ShouldUpdateSuccessfully()
    {
        var profileId = Guid.NewGuid();
        var existingProfile = new StudentProfileModel
        {
            Id = profileId,
            Name = "Old Name",
            Grade = Grade.Primary1
        };
        _mockProfileRepo.Setup(r => r.GetByIdAsync(profileId)).ReturnsAsync(existingProfile);
        _mockProfileRepo.Setup(r => r.UpdateAsync(It.IsAny<StudentProfileModel>())).ReturnsAsync(true);
        _mockUnitOfWork.Setup(u => u.SaveChangesAsync()).Returns(Task.FromResult(0));

        var result = await _service.UpdateAsync(profileId, "New Name", Grade.Middle2);

        Assert.True(result);
        Assert.Equal("New Name", existingProfile.Name);
        Assert.Equal(Grade.Middle2, existingProfile.Grade);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task UpdateAsync_WhenProfileNotFound_ShouldReturnFalse()
    {
        var profileId = Guid.NewGuid();
        _mockProfileRepo.Setup(r => r.GetByIdAsync(profileId)).ReturnsAsync((StudentProfileModel?)null);

        var result = await _service.UpdateAsync(profileId, "New Name", Grade.Middle2);

        Assert.False(result);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_WithUserIdsChange_ShouldReplaceMappings()
    {
        var profileId = Guid.NewGuid();
        var existingProfile = new StudentProfileModel
        {
            Id = profileId,
            Name = "Test",
            Grade = Grade.Middle1
        };
        _mockProfileRepo.Setup(r => r.GetByIdAsync(profileId)).ReturnsAsync(existingProfile);
        _mockProfileRepo.Setup(r => r.UpdateAsync(It.IsAny<StudentProfileModel>())).ReturnsAsync(true);
        _mockMappingRepo.Setup(r => r.DeleteByStudentIdAsync(profileId)).Returns(Task.CompletedTask);
        _mockMappingRepo.Setup(r => r.AddRangeAsync(It.IsAny<List<StudentUserMappingModel>>()))
            .Returns(Task.CompletedTask);
        _mockUnitOfWork.Setup(u => u.SaveChangesAsync()).Returns(Task.FromResult(0));

        var newUserIds = new List<string> { "newUser1", "newUser2", "newUser3" };
        var result = await _service.UpdateAsync(profileId, "Test", Grade.High1, newUserIds);

        Assert.True(result);
        _mockMappingRepo.Verify(r => r.DeleteByStudentIdAsync(profileId), Times.Once);
        _mockMappingRepo.Verify(r => r.AddRangeAsync(It.Is<List<StudentUserMappingModel>>(
            mappings => mappings.Count == 3)), Times.Once);
    }

    [Fact]
    public async Task GetByIdAsync_WhenProfileExists_ShouldReturnWithUserIds()
    {
        var profileId = Guid.NewGuid();
        var existingProfile = new StudentProfileModel
        {
            Id = profileId,
            Name = "Test",
            Grade = Grade.Middle1
        };
        var mappings = new List<StudentUserMappingModel>
        {
            new StudentUserMappingModel { StudentId = profileId, UserId = "user1" },
            new StudentUserMappingModel { StudentId = profileId, UserId = "user2" }
        };
        _mockProfileRepo.Setup(r => r.GetByIdAsync(profileId)).ReturnsAsync(existingProfile);
        _mockMappingRepo.Setup(r => r.GetByStudentIdAsync(profileId)).ReturnsAsync(mappings);

        var result = await _service.GetByIdAsync(profileId);

        Assert.NotNull(result);
        Assert.Equal(2, result.UserIds.Count);
        Assert.Contains("user1", result.UserIds);
        Assert.Contains("user2", result.UserIds);
    }

    [Fact]
    public async Task GetByIdAsync_WhenProfileNotFound_ShouldReturnNull()
    {
        var profileId = Guid.NewGuid();
        _mockProfileRepo.Setup(r => r.GetByIdAsync(profileId)).ReturnsAsync((StudentProfileModel?)null);

        var result = await _service.GetByIdAsync(profileId);

        Assert.Null(result);
    }

    [Fact]
    public async Task DeleteAsync_WhenProfileExists_ShouldDeleteSuccessfully()
    {
        var profileId = Guid.NewGuid();
        var existingProfile = new StudentProfileModel { Id = profileId };
        _mockProfileRepo.Setup(r => r.GetByIdAsync(profileId)).ReturnsAsync(existingProfile);
        _mockMappingRepo.Setup(r => r.DeleteByStudentIdAsync(profileId)).Returns(Task.CompletedTask);
        _mockProfileRepo.Setup(r => r.DeleteAsync(profileId)).ReturnsAsync(true);
        _mockUnitOfWork.Setup(u => u.SaveChangesAsync()).Returns(Task.FromResult(0));

        var result = await _service.DeleteAsync(profileId);

        Assert.True(result);
        _mockMappingRepo.Verify(r => r.DeleteByStudentIdAsync(profileId), Times.Once);
        _mockProfileRepo.Verify(r => r.DeleteAsync(profileId), Times.Once);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task DeleteAsync_WhenProfileNotFound_ShouldReturnFalse()
    {
        var profileId = Guid.NewGuid();
        _mockProfileRepo.Setup(r => r.GetByIdAsync(profileId)).ReturnsAsync((StudentProfileModel?)null);

        var result = await _service.DeleteAsync(profileId);

        Assert.False(result);
        _mockUnitOfWork.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task ListAsync_ShouldReturnProfilesWithUserIds()
    {
        var profileId1 = Guid.NewGuid();
        var profileId2 = Guid.NewGuid();
        var profiles = new List<StudentProfileModel>
        {
            new StudentProfileModel { Id = profileId1, Name = "Student1", Grade = Grade.Middle1 },
            new StudentProfileModel { Id = profileId2, Name = "Student2", Grade = Grade.High1 }
        };
        var mappings1 = new List<StudentUserMappingModel>
        {
            new StudentUserMappingModel { StudentId = profileId1, UserId = "user1" }
        };
        var mappings2 = new List<StudentUserMappingModel>
        {
            new StudentUserMappingModel { StudentId = profileId2, UserId = "user2" },
            new StudentUserMappingModel { StudentId = profileId2, UserId = "user3" }
        };

        _mockProfileRepo.Setup(r => r.ListAsync(null, null, 1, 10))
            .ReturnsAsync((profiles, 2));
        _mockMappingRepo.Setup(r => r.GetByStudentIdAsync(profileId1)).ReturnsAsync(mappings1);
        _mockMappingRepo.Setup(r => r.GetByStudentIdAsync(profileId2)).ReturnsAsync(mappings2);

        var (items, totalCount) = await _service.ListAsync(null, null, 1, 10);

        Assert.Equal(2, totalCount);
        Assert.Equal(2, items.Count);
        Assert.Single(items[0].UserIds);
        Assert.Equal(2, items[1].UserIds.Count);
    }

}
