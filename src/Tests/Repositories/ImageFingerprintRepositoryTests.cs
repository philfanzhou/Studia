using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.Student.Domain.Models;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public class ImageFingerprintRepositoryTests : IDisposable
{
    private readonly StudentDbContext _dbContext;
    private readonly ImageFingerprintRepository _repository;

    public ImageFingerprintRepositoryTests()
    {
        var options = new DbContextOptionsBuilder<StudentDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _dbContext = new StudentDbContext(options);
        _dbContext.Database.EnsureCreated();
        _repository = new ImageFingerprintRepository(_dbContext);
    }

    public void Dispose()
    {
        _dbContext.Dispose();
    }

    [Fact]
    public async Task AddRangeAsync_ShouldAddAllFingerprints()
    {
        var models = new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash1", StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "uploads/s1/img1.jpg", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash2", StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "uploads/s1/img2.jpg", CreatedAt = DateTimeOffset.UtcNow },
        };

        await _repository.AddRangeAsync(models);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var allPaths = await _repository.GetAllOssPathsAsync();
        Assert.Equal(2, allPaths.Count);
        Assert.Contains("uploads/s1/img1.jpg", allPaths);
        Assert.Contains("uploads/s1/img2.jpg", allPaths);
    }

    [Fact]
    public async Task GetByHashesAndStudentIdAsync_ShouldReturnMatchingFingerprints()
    {
        var studentId = Guid.NewGuid();
        var recordId = Guid.NewGuid();
        var models = new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash1", StudentId = studentId.ToString(), UploadRecordId = recordId, OssPath = "p1", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash2", StudentId = studentId.ToString(), UploadRecordId = recordId, OssPath = "p2", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash3", StudentId = "other-student", UploadRecordId = Guid.NewGuid(), OssPath = "p3", CreatedAt = DateTimeOffset.UtcNow },
        };
        await _repository.AddRangeAsync(models);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var result = await _repository.GetByHashesAndStudentIdAsync(new List<string> { "hash1", "hash3" }, studentId.ToString());

        Assert.Single(result);
        Assert.Equal("hash1", result[0].Hash);
        Assert.DoesNotContain(result, r => r.StudentId == "other-student");
    }

    [Fact]
    public async Task GetByHashesAndStudentIdAsync_WhenNoMatch_ShouldReturnEmptyList()
    {
        var result = await _repository.GetByHashesAndStudentIdAsync(new List<string> { "nonexistent" }, "any-student");
        Assert.Empty(result);
    }

    [Fact]
    public async Task RemoveByUploadRecordIdAsync_ShouldDeleteFingerprints()
    {
        var recordId = Guid.NewGuid();
        var models = new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash1", StudentId = "s1", UploadRecordId = recordId, OssPath = "p1", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash2", StudentId = "s1", UploadRecordId = recordId, OssPath = "p2", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash3", StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p3", CreatedAt = DateTimeOffset.UtcNow },
        };
        await _repository.AddRangeAsync(models);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        await _repository.RemoveByUploadRecordIdAsync(recordId);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var remaining = await _repository.GetAllOssPathsAsync();
        Assert.Single(remaining);
        Assert.Contains("p3", remaining);
    }

    [Fact]
    public async Task RemoveByOssPathAsync_ShouldDeleteMatchingFingerprint()
    {
        var recordId = Guid.NewGuid();
        var models = new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash1", StudentId = "s1", UploadRecordId = recordId, OssPath = "uploads/target.jpg", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash2", StudentId = "s1", UploadRecordId = recordId, OssPath = "uploads/other.jpg", CreatedAt = DateTimeOffset.UtcNow },
        };
        await _repository.AddRangeAsync(models);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        await _repository.RemoveByOssPathAsync("uploads/target.jpg");
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var remaining = await _repository.GetAllOssPathsAsync();
        Assert.Single(remaining);
        Assert.Contains("uploads/other.jpg", remaining);
    }

    [Fact]
    public async Task RemoveByOssPathAsync_WhenPathNotExists_ShouldNotThrow()
    {
        await _repository.RemoveByOssPathAsync("nonexistent/path.jpg");
        // Should not throw
    }

    [Fact]
    public async Task ExistsByOssPathAsync_WhenExists_ShouldReturnTrue()
    {
        var recordId = Guid.NewGuid();
        await _repository.AddRangeAsync(new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash1", StudentId = "s1", UploadRecordId = recordId, OssPath = "uploads/exists.jpg", CreatedAt = DateTimeOffset.UtcNow }
        });
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var exists = await _repository.ExistsByOssPathAsync("uploads/exists.jpg");
        Assert.True(exists);
    }

    [Fact]
    public async Task ExistsByOssPathAsync_WhenNotExists_ShouldReturnFalse()
    {
        var exists = await _repository.ExistsByOssPathAsync("uploads/nonexistent.jpg");
        Assert.False(exists);
    }

    [Fact]
    public async Task GetAllOssPathsAsync_ShouldReturnDistinctPaths()
    {
        var recordId = Guid.NewGuid();
        var models = new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash1", StudentId = "s1", UploadRecordId = recordId, OssPath = "p1", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash2", StudentId = "s1", UploadRecordId = recordId, OssPath = "p1", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "hash3", StudentId = "s1", UploadRecordId = recordId, OssPath = "p2", CreatedAt = DateTimeOffset.UtcNow },
        };
        await _repository.AddRangeAsync(models);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var paths = await _repository.GetAllOssPathsAsync();
        Assert.Equal(2, paths.Count);
    }

    [Fact]
    public async Task GetSyntheticHashRowsAsync_ShouldReturnOnlyGuidFormHashes()
    {
        var guidHash = Guid.NewGuid().ToString();
        var realHexHash = new string('a', 64);
        var nonGuid36Hash = new string('b', 36);
        var models = new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = guidHash, StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p1", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = realHexHash, StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p2", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = nonGuid36Hash, StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p3", CreatedAt = DateTimeOffset.UtcNow },
        };
        await _repository.AddRangeAsync(models);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var rows = await _repository.GetSyntheticHashRowsAsync(100);

        Assert.Single(rows);
        Assert.Equal(guidHash, rows[0].Hash);
        Assert.Equal("p1", rows[0].OssPath);
    }

    [Fact]
    public async Task GetSyntheticHashRowsAsync_ShouldRespectBatchSize()
    {
        var models = new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = Guid.NewGuid().ToString(), StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p1", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = Guid.NewGuid().ToString(), StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p2", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = Guid.NewGuid().ToString(), StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p3", CreatedAt = DateTimeOffset.UtcNow },
        };
        await _repository.AddRangeAsync(models);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var rows = await _repository.GetSyntheticHashRowsAsync(2);
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task GetSyntheticHashRowsAsync_WhenNoneMatch_ShouldReturnEmptyList()
    {
        await _repository.AddRangeAsync(new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = new string('c', 64), StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p1", CreatedAt = DateTimeOffset.UtcNow }
        });
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var rows = await _repository.GetSyntheticHashRowsAsync(100);
        Assert.Empty(rows);
    }

    [Fact]
    public async Task UpdateHashAsync_ShouldUpdateOnlyTargetRow()
    {
        var targetId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var models = new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = targetId, Hash = Guid.NewGuid().ToString(), StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p1", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = otherId, Hash = Guid.NewGuid().ToString(), StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p2", CreatedAt = DateTimeOffset.UtcNow },
        };
        await _repository.AddRangeAsync(models);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var newHash = new string('d', 64);
        await _repository.UpdateHashAsync(targetId, newHash);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var target = await _repository.GetByHashesAndStudentIdAsync(new List<string> { newHash }, "s1");
        Assert.Single(target);
        Assert.Equal(targetId, target[0].Id);

        var other = await _repository.GetByHashesAndStudentIdAsync(new List<string> { models[1].Hash }, "s1");
        Assert.Single(other);
        Assert.Equal(otherId, other[0].Id);
    }

    [Fact]
    public async Task UpdateHashAsync_WhenRowMissing_ShouldNotThrow()
    {
        await _repository.UpdateHashAsync(Guid.NewGuid(), new string('e', 64));
        // Should not throw
    }

    [Fact]
    public async Task RemoveByIdAsync_ShouldRemoveOnlyTargetRow()
    {
        var targetId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var models = new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = targetId, Hash = Guid.NewGuid().ToString(), StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p1", CreatedAt = DateTimeOffset.UtcNow },
            new ImageFingerprintModel { Id = otherId, Hash = Guid.NewGuid().ToString(), StudentId = "s1", UploadRecordId = Guid.NewGuid(), OssPath = "p2", CreatedAt = DateTimeOffset.UtcNow },
        };
        await _repository.AddRangeAsync(models);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        await _repository.RemoveByIdAsync(targetId);
        await new UnitOfWork(_dbContext).SaveChangesAsync();

        var paths = await _repository.GetAllOssPathsAsync();
        Assert.Single(paths);
        Assert.Contains("p2", paths);
    }

    [Fact]
    public async Task RemoveByIdAsync_WhenRowMissing_ShouldNotThrow()
    {
        await _repository.RemoveByIdAsync(Guid.NewGuid());
        // Should not throw
    }
}
