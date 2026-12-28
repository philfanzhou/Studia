using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Microsoft.AspNetCore.Http;
using Ruoyu.Study.Student.Service;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Xunit;
using DomainUploadStatus = Ruoyu.Study.Student.Domain.Services.UploadStatus;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>
/// Upload record state machine tests: covers valid transitions, invalid transitions,
/// Returned state flow, and Processing lock logic.
/// Status enum: Pending=1, Processing=2, Returned=5
/// </summary>
public class UploadRecordStateTests : IDisposable
{
    private readonly StudentDbContext _dbContext;
    private readonly ImageUploadRecordRepository _uploadRecordRepo;
    private readonly ImageFingerprintRepository _fingerprintRepo;
    private readonly UnitOfWork _unitOfWork;
    private readonly Mock<IOssService> _ossServiceMock;
    private readonly ImageUploadDomainService _domainService;

    public UploadRecordStateTests()
    {
        var options = new DbContextOptionsBuilder<StudentDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _dbContext = new StudentDbContext(options);
        _dbContext.Database.EnsureCreated();

        _uploadRecordRepo = new ImageUploadRecordRepository(_dbContext);
        _fingerprintRepo = new ImageFingerprintRepository(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
        _ossServiceMock = new Mock<IOssService>();

        _domainService = new ImageUploadDomainService(
            _uploadRecordRepo,
            _fingerprintRepo,
            _unitOfWork,
            _ossServiceMock.Object,
            Mock.Of<IUploadAnalysisQueue>(),
            Mock.Of<ILogger<ImageUploadDomainService>>(), new global::Ruoyu.Study.Student.Domain.Tests.TestSourceObjectProtection());
    }

    public void Dispose() => _dbContext.Dispose();

    [Fact]
    public async Task UploadPageUsesOnlyCurrentOwnedImage()
    {
        const string key = "uploads/student-1/2026/01/01/legacy/upload_0.jpg";
        var item = await SeedRecordAsync(paths: [key, "uploads/student-2/a.jpg",
            "uploads/student-1/../student-2/page.jpg", "uploads/originals/a.jpg"]);
        var http = new DefaultHttpContext();
        Task<IResult> Read(string student, int page) => ImageUploadHttpEndpoints.ReadUploadPageAsync(
            student, item.Id, page, _domainService, _ossServiceMock.Object, http);
        foreach (var page in new[] { -1, 0, 2, 3, 4, 5 })
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.NotFound>(await Read("student-1", page));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.NotFound>(await Read("student-2", 1));
        _ossServiceMock.VerifyNoOtherCalls();
        _ossServiceMock.Setup(x => x.ObjectExistsAsync(key)).ReturnsAsync(true);
        _ossServiceMock.Setup(x => x.DownloadAsync(key)).ReturnsAsync(new MemoryStream([1, 2, 3]));
        Assert.Equal("image/jpeg", Assert.IsAssignableFrom<IContentTypeHttpResult>(await Read("student-1", 1)).ContentType);
        Assert.Equal("private, no-store", http.Response.Headers.CacheControl.ToString());
        _ossServiceMock.Verify(x => x.DownloadAsync(key), Times.Once);
    }

    private async Task<ImageUploadRecordModel> SeedRecordAsync(
        string studentId = "student-1",
        List<string>? paths = null,
        DomainUploadStatus status = DomainUploadStatus.Pending)
    {
        var pathList = paths ?? new List<string> { "uploads/test/img1.jpg", "uploads/test/img2.jpg" };
        var record = new ImageUploadRecordModel
        {
            Id = Guid.NewGuid(),
            StudentId = studentId,
            Status = (int)status,
            ImagePaths = pathList.Select(p => new ImagePathEntry { Path = p, Type = "mistake" }).ToList(),
            ImageRotations = new List<int>(),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        await _dbContext.SeedUploadAsync(record);
        await _unitOfWork.SaveChangesAsync();
        return record;
    }

    // ============================================================
    // Pending -> Processing valid transition (via ResetUploadRecordStatusAsync)
    // ============================================================

    [Fact]
    public async Task Processing_To_Pending_ShouldSucceedViaReset()
    {
        var record = await SeedRecordAsync(status: DomainUploadStatus.Processing);

        var result = await _domainService.ResetUploadRecordStatusAsync(record.Id, "student-1", DomainUploadStatus.Pending);

        Assert.True(result);
        var updated = await _uploadRecordRepo.GetByIdAndStudentIdAsync(record.Id, "student-1");
        Assert.NotNull(updated);
        Assert.Equal((int)DomainUploadStatus.Pending, updated.Status);
    }

    // ============================================================
    // Invalid transitions: Processing state blocks deletion
    // ============================================================

    [Fact]
    public async Task Delete_ProcessingRecord_ShouldFail()
    {
        var record = await SeedRecordAsync(status: DomainUploadStatus.Processing);

        var result = await _domainService.DeleteUploadRecordAsync(record.Id, "student-1");

        Assert.False(result);
        var stillExists = await _uploadRecordRepo.GetByIdAndStudentIdAsync(record.Id, "student-1");
        Assert.NotNull(stillExists);
    }

    [Fact]
    public async Task Delete_PendingRecord_ShouldSucceed()
    {
        _ossServiceMock
            .Setup(x => x.DeleteAsync(It.IsAny<string>()))
            .ReturnsAsync(true);

        var record = await SeedRecordAsync(status: DomainUploadStatus.Pending);

        var result = await _domainService.DeleteUploadRecordAsync(record.Id, "student-1");

        Assert.True(result);
        var deleted = await _uploadRecordRepo.GetByIdAndStudentIdAsync(record.Id, "student-1");
        Assert.Null(deleted);
    }

    // ============================================================
    // Processing state lock: RemoveImage/RemoveImages blocked
    // ============================================================

    [Fact]
    public async Task RemoveImageFromRecord_ProcessingRecord_ShouldFail()
    {
        var record = await SeedRecordAsync(
            status: DomainUploadStatus.Processing,
            paths: new List<string> { "uploads/test/img1.jpg", "uploads/test/img2.jpg" });

        var result = await _domainService.RemoveImageFromRecordAsync(record.Id, "student-1", 0);

        Assert.False(result.Success);
        Assert.Contains("being processed", result.Message);
    }

    [Fact]
    public async Task RemoveImageFromRecord_PendingRecord_ShouldSucceed()
    {
        _ossServiceMock
            .Setup(x => x.DeleteAsync(It.IsAny<string>()))
            .ReturnsAsync(true);

        var record = await SeedRecordAsync(
            status: DomainUploadStatus.Pending,
            paths: new List<string> { "uploads/test/img1.jpg", "uploads/test/img2.jpg" });

        var result = await _domainService.RemoveImageFromRecordAsync(record.Id, "student-1", 0);

        Assert.True(result.Success);
        Assert.Equal(1, result.RemainingImageCount);
        Assert.False(result.RecordDeleted);
    }

    [Fact]
    public async Task RemoveImageFromRecord_PendingRecord_LastImage_ShouldDeleteRecord()
    {
        _ossServiceMock
            .Setup(x => x.DeleteAsync(It.IsAny<string>()))
            .ReturnsAsync(true);

        var record = await SeedRecordAsync(
            status: DomainUploadStatus.Pending,
            paths: new List<string> { "uploads/test/img1.jpg" });

        var result = await _domainService.RemoveImageFromRecordAsync(record.Id, "student-1", 0);

        Assert.True(result.Success);
        Assert.True(result.RecordDeleted);
        Assert.Equal(0, result.RemainingImageCount);

        var deleted = await _uploadRecordRepo.GetByIdAndStudentIdAsync(record.Id, "student-1");
        Assert.Null(deleted);
    }

    // ============================================================
    // DeleteUploadRecordAfterReview logic
    // ============================================================

    [Fact]
    public async Task DeleteAfterReview_RecordWithNoImages_ShouldDelete()
    {
        var record = await SeedRecordAsync(
            status: DomainUploadStatus.Processing,
            paths: new List<string>());

        var result = await _domainService.DeleteUploadRecordAfterReviewAsync(record.Id, "student-1");

        Assert.True(result);
        var deleted = await _uploadRecordRepo.GetByIdAndStudentIdAsync(record.Id, "student-1");
        Assert.Null(deleted);
    }

    [Fact]
    public async Task DeleteAfterReview_RecordWithImages_ShouldNotDelete()
    {
        var record = await SeedRecordAsync(
            status: DomainUploadStatus.Processing,
            paths: new List<string> { "uploads/test/img1.jpg" });

        var result = await _domainService.DeleteUploadRecordAfterReviewAsync(record.Id, "student-1");

        Assert.False(result);
        var stillExists = await _uploadRecordRepo.GetByIdAndStudentIdAsync(record.Id, "student-1");
        Assert.NotNull(stillExists);
    }

    [Fact]
    public async Task DeleteAfterReview_NonExistentRecord_ShouldReturnTrue()
    {
        var result = await _domainService.DeleteUploadRecordAfterReviewAsync(Guid.NewGuid(), "student-1");

        Assert.True(result);
    }
}
