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

public class StudentOpenSubjectDomainServiceTests
{
    private readonly Mock<IStudentOpenSubjectRepository> _mockRepo;
    private readonly StudentOpenSubjectDomainService _service;

    public StudentOpenSubjectDomainServiceTests()
    {
        _mockRepo = new Mock<IStudentOpenSubjectRepository>();
        _service = new StudentOpenSubjectDomainService(_mockRepo.Object);
    }

    [Fact]
    public async Task GetActiveSubjectsAsync_ShouldCallRepository()
    {
        var studentId = Guid.NewGuid();
        var date = new DateOnly(2026, 6, 7);
        var expected = new List<StudentOpenSubjectModel>
        {
            new StudentOpenSubjectModel { Id = Guid.NewGuid(), StudentId = studentId, Subject = 1, OpenStartDate = date.AddDays(-10), OpenEndDate = date.AddDays(10) }
        };
        _mockRepo.Setup(r => r.GetActiveByStudentIdAsync(studentId, date)).ReturnsAsync(expected);

        var result = await _service.GetActiveSubjectsAsync(studentId, date);

        Assert.Single(result);
        Assert.Equal(1, result[0].Subject);
        _mockRepo.Verify(r => r.GetActiveByStudentIdAsync(studentId, date), Times.Once);
    }

    [Fact]
    public async Task GetActiveSubjectsAsync_WhenNoActiveSubjects_ShouldReturnEmptyList()
    {
        var studentId = Guid.NewGuid();
        _mockRepo.Setup(r => r.GetActiveByStudentIdAsync(studentId, It.IsAny<DateOnly>())).ReturnsAsync(new List<StudentOpenSubjectModel>());

        var result = await _service.GetActiveSubjectsAsync(studentId);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetAllSubjectsAsync_ShouldReturnAllSubjects()
    {
        var studentId = Guid.NewGuid();
        var subjects = new List<StudentOpenSubjectModel>
        {
            new StudentOpenSubjectModel { Id = Guid.NewGuid(), StudentId = studentId, Subject = 1 },
            new StudentOpenSubjectModel { Id = Guid.NewGuid(), StudentId = studentId, Subject = 2 },
        };
        _mockRepo.Setup(r => r.GetByStudentIdAsync(studentId)).ReturnsAsync(subjects);

        var result = await _service.GetAllSubjectsAsync(studentId);

        Assert.Equal(2, result.Count);
        _mockRepo.Verify(r => r.GetByStudentIdAsync(studentId), Times.Once);
    }

    [Fact]
    public async Task SetStudentSubjectsAsync_ShouldUpsertBatch()
    {
        var studentId = Guid.NewGuid();
        var subjects = new List<(int subject, DateOnly startDate, DateOnly? endDate)>
        {
            (1, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
            (2, new DateOnly(2026, 6, 1), null),
        };

        await _service.SetStudentSubjectsAsync(studentId, subjects);

        _mockRepo.Verify(r => r.UpsertBatchAsync(studentId, It.Is<List<StudentOpenSubjectModel>>(list =>
            list.Count == 2 &&
            list.Exists(m => m.Subject == 1 && m.OpenEndDate == new DateOnly(2026, 12, 31)) &&
            list.Exists(m => m.Subject == 2 && m.OpenEndDate == null)
        )), Times.Once);
    }

    [Fact]
    public async Task SetStudentSubjectsAsync_ShouldAssignCorrectStudentId()
    {
        var studentId = Guid.NewGuid();
        var subjects = new List<(int subject, DateOnly startDate, DateOnly? endDate)>
        {
            (1, new DateOnly(2026, 1, 1), null),
        };

        await _service.SetStudentSubjectsAsync(studentId, subjects);

        _mockRepo.Verify(r => r.UpsertBatchAsync(studentId, It.Is<List<StudentOpenSubjectModel>>(list =>
            list.All(m => m.StudentId == studentId)
        )), Times.Once);
    }

    [Fact]
    public async Task ClearStudentSubjectsAsync_ShouldDeleteByStudentId()
    {
        var studentId = Guid.NewGuid();

        await _service.ClearStudentSubjectsAsync(studentId);

        _mockRepo.Verify(r => r.DeleteByStudentIdAsync(studentId), Times.Once);
    }

    [Fact]
    public async Task HasActiveSubjectAsync_WhenSubjectIsActive_ShouldReturnTrue()
    {
        var studentId = Guid.NewGuid();
        var date = new DateOnly(2026, 6, 7);
        var activeSubjects = new List<StudentOpenSubjectModel>
        {
            new StudentOpenSubjectModel { Id = Guid.NewGuid(), StudentId = studentId, Subject = 1, OpenStartDate = date.AddDays(-10), OpenEndDate = date.AddDays(10) }
        };
        _mockRepo.Setup(r => r.GetActiveByStudentIdAsync(studentId, It.IsAny<DateOnly>())).ReturnsAsync(activeSubjects);

        var result = await _service.HasActiveSubjectAsync(studentId, 1);

        Assert.True(result);
    }

    [Fact]
    public async Task HasActiveSubjectAsync_WhenSubjectIsNotActive_ShouldReturnFalse()
    {
        var studentId = Guid.NewGuid();
        _mockRepo.Setup(r => r.GetActiveByStudentIdAsync(studentId, It.IsAny<DateOnly>())).ReturnsAsync(new List<StudentOpenSubjectModel>());

        var result = await _service.HasActiveSubjectAsync(studentId, 999);

        Assert.False(result);
    }

    [Fact]
    public async Task HasActiveSubjectAsync_WhenSubjectIsExpired_ShouldReturnFalse()
    {
        var studentId = Guid.NewGuid();
        // Repository filters by date - a subject expired yesterday would NOT be returned
        // when querying for today (June 7, 2026). The mock should return empty list.
        _mockRepo.Setup(r => r.GetActiveByStudentIdAsync(studentId, It.IsAny<DateOnly>())).ReturnsAsync(new List<StudentOpenSubjectModel>());

        var result = await _service.HasActiveSubjectAsync(studentId, 3);

        Assert.False(result);
    }
}
