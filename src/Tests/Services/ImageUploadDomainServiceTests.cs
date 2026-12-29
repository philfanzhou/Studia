using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Moq;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Services;
using Xunit;
using Ruoyu.Study.Student.Database.Entities;

namespace Ruoyu.Study.Student.Domain.Tests;

public class ImageUploadDomainServiceTests : TestBase
{
    private readonly ImageUploadDomainService _service;

    public ImageUploadDomainServiceTests()
    {
        _service = new ImageUploadDomainService(
            _imageUploadRecordRepository,
            _imageFingerprintRepository,
            _unitOfWork,
            _mockOssService.Object,
            _uploadAnalysisQueue,
            _mockImageUploadLogger.Object, new global::Ruoyu.Study.Student.Domain.Tests.TestSourceObjectProtection());
    }

    [Theory]
    [InlineData("uploads/a.jpg", true)]
    [InlineData("homework/old.jpg", true)]
    [InlineData("uploads/originals/private.jpg", false)]
    [InlineData("uploads/../emenda/x.jpg", false)]
    [InlineData("mistakes/a.jpg", false)]
    [InlineData("questions/a.jpg", false)]
    public void OnlyStudentImagesCanBeSignedOrRemoved(string key, bool allowed)
        => Assert.Equal(allowed, SharedOriginalKeys.IsStudentImage(key));

    [Fact]
    public async Task DedicatedBucketDoesNotProbeOrRewriteForeignKeys()
    {
        var service = new ImageUploadDomainService(_imageUploadRecordRepository, _imageFingerprintRepository,
            _unitOfWork, _mockOssService.Object, _uploadAnalysisQueue, _mockImageUploadLogger.Object,
            new TestSourceObjectProtection(), new OssOptions { DedicatedBucket = true });
        var foreign = new ImageFingerprintModel { OssPath = "mistakes/s1/a.jpg" };
        Assert.True(await service.ValidateAndUpdateFingerprintAsync(foreign));
        Assert.Equal(SyntheticFingerprintReconcileOutcome.Deferred, await service.ReconcileSyntheticFingerprintAsync(foreign));
        _mockOssService.VerifyNoOtherCalls();
        var own = new ImageFingerprintModel { OssPath = "uploads/s1/a.jpg" };
        await service.ValidateAndUpdateFingerprintAsync(own);
        _mockOssService.Verify(o => o.ObjectExistsAsync("mistakes/s1/a.jpg"), Times.Never);
        _mockOssService.Verify(o => o.ObjectExistsAsync("homework/s1/a.jpg"), Times.Never);
    }

    private async Task SeedUploadAsync(ImageUploadRecordModel record, List<byte[]> images)
    {
        record.Id = Guid.NewGuid();
        record.ImagePaths = images.Select((_, i) => new ImagePathEntry { Path = $"uploads/{record.StudentId}/{record.Id}/page-{i}.jpg" }).ToList();
        await _dbContext.SeedUploadAsync(record);
        await _imageFingerprintRepository.AddRangeAsync(images.Select((bytes, i) => new ImageFingerprintModel
        {
            Hash = ComputeSha256Hash(bytes), StudentId = record.StudentId, UploadRecordId = record.Id,
            ImageIndex = i, OssPath = record.ImagePaths[i].Path, CreatedAt = record.CreatedAt
        }).ToList());
        await _unitOfWork.SaveChangesAsync();
        // Operations under test that rewrite an image (for example rotation) upload the new bytes.
        _mockOssService.Setup(x => x.UploadAsync(
                It.IsAny<byte[]>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<OssBucket>(),
                It.IsAny<string?>()))
            .ReturnsAsync((byte[] _, string fileName, string _, OssBucket _, string? folder) => $"uploads/{folder}/{fileName}");
    }

    [Fact]
    public async Task GetUploadRecordAsync_ShouldReturnRecord()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);

        var fetched = await _service.GetUploadRecordAsync(record.Id, "student-1");

        Assert.NotNull(fetched);
        Assert.Equal(record.Id, fetched.Id);
        Assert.Equal("student-1", fetched.StudentId);
    }

    [Fact]
    public async Task GetUploadRecordAsync_WithWrongStudentId_ShouldReturnNull()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);

        var fetched = await _service.GetUploadRecordAsync(record.Id, "student-2");

        Assert.Null(fetched);
    }

    [Fact]
    public async Task DeleteUploadRecordAsync_WhenPending_ShouldDelete()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        _mockOssService.Setup(x => x.DeleteAsync(It.IsAny<string>())).ReturnsAsync(true);

        await SeedUploadAsync(record, images);

        var deleted = await _service.DeleteUploadRecordAsync(record.Id, "student-1");

        Assert.True(deleted);
        var fetched = await _service.GetUploadRecordAsync(record.Id, "student-1");
        Assert.Null(fetched);
    }

    [Fact]
    public async Task DeleteUploadRecordAsync_WhenProcessing_ShouldNotDelete()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);

        var entity = await _dbContext.ImageUploadRecords.FindAsync(record.Id);
        Assert.NotNull(entity);
        entity.Status = (int)UploadStatus.Processing;
        await _unitOfWork.SaveChangesAsync();

        var deleted = await _service.DeleteUploadRecordAsync(record.Id, "student-1");

        Assert.False(deleted);
    }

    [Fact]
    public async Task CheckImagesExistAsync_ShouldReturnCorrectResults()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var image1 = new byte[] { 1, 2, 3 };
        var image2 = new byte[] { 4, 5, 6 };
        var images = new List<byte[]> { image1, image2 };

        await SeedUploadAsync(record, images);

        var hash1 = ComputeSha256Hash(image1);
        var hash3 = "nonexistent_hash";

        var results = await _service.CheckImagesExistAsync("student-1", new List<string> { hash1, hash3, hash1 });

        Assert.Equal(3, results.Count);
        Assert.True(results[0].Exists);
        Assert.False(results[1].Exists);
        Assert.True(results[2].Exists);
        Assert.Equal(2, results[2].ImageIndex);
        Assert.Equal(results[0].UploadRecordId, results[2].UploadRecordId);
    }

    [Fact]
    public async Task GetUploadRecordsAsync_ShouldReturnPagedResults()
    {
        for (int i = 0; i < 5; i++)
        {
            var record = new ImageUploadRecordModel
            {
                StudentId = "student-1"
            };
            var images = new List<byte[]> { new byte[] { (byte)(i + 1) } };

            await SeedUploadAsync(record, images);
        }

        var (items, totalCount) = await _service.GetUploadRecordsAsync("student-1", 0, 1, 3);

        Assert.Equal(5, totalCount);
        Assert.Equal(3, items.Count);
    }

    private static string ComputeSha256Hash(byte[] data)
    {
        var hashBytes = System.Security.Cryptography.SHA256.HashData(data);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    [Fact]
    public async Task DeleteUploadRecordAfterReviewAsync_ShouldNotDeleteWhenRecordHasRemainingImages()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 }, new byte[] { 4, 5, 6 } };

        await SeedUploadAsync(record, images);

        var entity = await _dbContext.ImageUploadRecords.FindAsync(record.Id);
        entity!.Status = (int)UploadStatus.Processing;
        await _unitOfWork.SaveChangesAsync();

        // Record has 2 images - should NOT be deleted
        var result = await _service.DeleteUploadRecordAfterReviewAsync(record.Id, "student-1");

        Assert.False(result);

        var existingRecord = await _service.GetUploadRecordAsync(record.Id, "student-1");
        Assert.NotNull(existingRecord);
    }

    [Fact]
    public async Task DeleteUploadRecordAfterReviewAsync_ShouldDeleteWhenNoRemainingImages()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);

        var entity = await _dbContext.ImageUploadRecords.FindAsync(record.Id);
        entity!.Status = (int)UploadStatus.Processing;
        entity!.ImagePaths = "[]"; // Simulate all images having been assigned/removed externally
        await _unitOfWork.SaveChangesAsync();

        var result = await _service.DeleteUploadRecordAfterReviewAsync(record.Id, "student-1");

        Assert.True(result);
    }

    [Fact]
    public async Task DeleteUploadRecordAfterReviewAsync_ShouldReturnTrueWhenRecordNotFound()
    {
        var result = await _service.DeleteUploadRecordAfterReviewAsync(Guid.NewGuid(), "nonexistent");

        Assert.True(result); // Idempotent - record doesn't exist, treat as success
    }

    [Fact]
    public async Task RemoveImageFromRecordAsync_WhenLastImage_ShouldDeleteRecord()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);
        
        var result = await _service.RemoveImageFromRecordAsync(
            record.Id,
            "student-1", 
            0);
        
        Assert.True(result.Success);
        Assert.True(result.RecordDeleted);
        Assert.Equal(0, result.RemainingImageCount);
        
        var deletedRecord = await _service.GetUploadRecordAsync(record.Id, "student-1");
        Assert.Null(deletedRecord);
    }

    [Fact]
    public async Task RotateUploadImageAsync_WhenImageRotated_ShouldUpdateRecord()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        // 创建一个简单的测试图像 (1x1 像素的黑色 JPEG)
        var testImageData = Convert.FromBase64String(
            "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wAARCAABAAEDAREAAhEBAxEB/8QAFAABAAAAAAAAAAAAAAAAAAAACf/EABQQAQAAAAAAAAAAAAAAAAAAAAD/xAAUAQEAAAAAAAAAAAAAAAAAAAAA/9oADAMBAAIRAxEAPwDEAAAAAAD/2Q==");
        var images = new List<byte[]> { testImageData };

        _mockOssService.Setup(x => x.DownloadAsync(It.IsAny<string>()))
            .ReturnsAsync(new MemoryStream(testImageData));
        _mockOssService.Setup(x => x.DeleteAsync(It.IsAny<string>()))
            .ReturnsAsync(true);

        await SeedUploadAsync(record, images);
        
        var result = await _service.RotateUploadImageAsync(
            record.Id,
            "student-1", 
            0, 
            90);
        
        Assert.True(result);
        
        var updatedRecord = await _service.GetUploadRecordAsync(record.Id, "student-1");
        Assert.NotNull(updatedRecord);
    }

    [Fact]
    public async Task RotateUploadImageAsync_WhenInvalidRotation_ShouldReturnFalse()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);
        
        var result = await _service.RotateUploadImageAsync(
            record.Id,
            "student-1", 
            0, 
            45);
        
        Assert.False(result);
    }

    [Fact]
    public async Task RotateUploadImageAsync_WhenImageIndexInvalid_ShouldReturnFalse()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);
        
        var result = await _service.RotateUploadImageAsync(
            record.Id,
            "student-1", 
            1, 
            90);
        
        Assert.False(result);
    }

    [Fact]
    public async Task RotateUploadImageAsync_WhenStudentIdMismatch_ShouldReturnFalse()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);

        var result = await _service.RotateUploadImageAsync(
            record.Id,
            "student-2",
            0,
            90);

        Assert.False(result);
    }

    [Fact]
    public async Task RotateImageAsync_WhenRecordNotFound_ShouldReturnFalse()
    {
        var result = await _service.RotateUploadImageAsync(Guid.NewGuid(), "student-1", 0, 90);

        Assert.False(result);
    }

    [Fact]
    public async Task RotateImageAsync_WhenImageIndexOutOfBounds_ShouldReturnFalse()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);

        var result = await _service.RotateUploadImageAsync(
            record.Id,
            "student-1",
            5,
            90);

        Assert.False(result);
    }

    [Fact]
    public async Task RotateImageAsync_WhenNegativeImageIndex_ShouldReturnFalse()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);

        var result = await _service.RotateUploadImageAsync(
            record.Id,
            "student-1",
            -1,
            90);

        Assert.False(result);
    }

    [Fact]
    public async Task RotateImageAsync_WhenRecordIsProcessing_ShouldReturnFalse()
    {
        var record = new ImageUploadRecordModel
        {
            StudentId = "student-1"
        };
        var images = new List<byte[]> { new byte[] { 1, 2, 3 } };

        await SeedUploadAsync(record, images);

        var entity = await _dbContext.ImageUploadRecords.FindAsync(record.Id);
        Assert.NotNull(entity);
        entity.Status = (int)UploadStatus.Processing;
        await _unitOfWork.SaveChangesAsync();

        var result = await _service.RotateUploadImageAsync(
            record.Id,
            "student-1",
            0,
            90);

        Assert.False(result);
    }

    // ============================================================
    // Lazy Validation & Reconciliation Tests (REQ-LAZY-01 ~ REQ-RECON-03)
    // ============================================================

    [Fact]
    public async Task FingerprintCleanup_OrphanedFingerprint_OssPathExists_ShouldKeep()
    {
        var fp = new ImageFingerprintModel
        {
            Hash = new string('b', 64),
            StudentId = "student-1",
            UploadRecordId = null, // orphan
            ImageIndex = 0,
            OssPath = "mistakes/student-1/img.jpg",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await _imageFingerprintRepository.AddRangeAsync(new List<ImageFingerprintModel> { fp });
        await _unitOfWork.SaveChangesAsync();

        _mockOssService.Setup(x => x.ObjectExistsAsync(fp.OssPath)).ReturnsAsync(true);

        var kept = await _service.ValidateAndUpdateFingerprintAsync(fp);
        await _unitOfWork.SaveChangesAsync();

        Assert.True(kept);
        Assert.True(await _imageFingerprintRepository.ExistsByOssPathAsync(fp.OssPath));
    }

    [Fact]
    public async Task FingerprintCleanup_OrphanedFingerprint_OssPathNotExists_ButMistakesPrefixExists_ShouldUpdatePath()
    {
        var fp = new ImageFingerprintModel
        {
            Hash = new string('b', 64),
            StudentId = "student-1",
            UploadRecordId = null,
            ImageIndex = 0,
            OssPath = "uploads/student-1/img.jpg",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await _imageFingerprintRepository.AddRangeAsync(new List<ImageFingerprintModel> { fp });
        await _unitOfWork.SaveChangesAsync();

        var newPath = "mistakes/student-1/img.jpg";
        _mockOssService.Setup(x => x.ObjectExistsAsync(fp.OssPath)).ReturnsAsync(false);
        _mockOssService.Setup(x => x.ObjectExistsAsync(newPath)).ReturnsAsync(true);

        var kept = await _service.ValidateAndUpdateFingerprintAsync(fp);
        await _unitOfWork.SaveChangesAsync();

        Assert.True(kept);
        Assert.Equal(newPath, fp.OssPath);
        Assert.True(await _imageFingerprintRepository.ExistsByOssPathAsync(newPath));
        Assert.False(await _imageFingerprintRepository.ExistsByOssPathAsync("uploads/student-1/img.jpg"));
    }

    [Fact]
    public async Task FingerprintCleanup_OrphanedFingerprint_AllPrefixesNotExist_ShouldDelete()
    {
        var fp = new ImageFingerprintModel
        {
            Hash = new string('b', 64),
            StudentId = "student-1",
            UploadRecordId = null,
            ImageIndex = 0,
            OssPath = "uploads/student-1/img.jpg",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await _imageFingerprintRepository.AddRangeAsync(new List<ImageFingerprintModel> { fp });
        await _unitOfWork.SaveChangesAsync();

        _mockOssService.Setup(x => x.ObjectExistsAsync(It.IsAny<string>())).ReturnsAsync(false);

        var kept = await _service.ValidateAndUpdateFingerprintAsync(fp);
        await _unitOfWork.SaveChangesAsync();

        Assert.False(kept);
        Assert.False(await _imageFingerprintRepository.ExistsByOssPathAsync(fp.OssPath));
    }

}
