using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Database.Repositories;

public class ImageFingerprintRepository : IImageFingerprintRepository
{
    private readonly StudentDbContext _dbContext;

    public ImageFingerprintRepository(StudentDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddRangeAsync(List<ImageFingerprintModel> models)
    {
        var entities = models.Select(m => new ImageFingerprintEntity
        {
            Id = m.Id,
            Hash = m.Hash,
            StudentId = m.StudentId,
            UploadRecordId = m.UploadRecordId,
            ImageIndex = m.ImageIndex,
            OssPath = m.OssPath,
            CreatedAt = m.CreatedAt
        }).ToList();
        await _dbContext.Set<ImageFingerprintEntity>().AddRangeAsync(entities).ConfigureAwait(false);
    }

    public async Task<List<ImageFingerprintModel>> GetByHashesAndStudentIdAsync(List<string> hashes, string studentId)
    {
        var entities = await _dbContext.Set<ImageFingerprintEntity>()
            .Where(f => hashes.Contains(f.Hash) && f.StudentId == studentId)
            .ToListAsync().ConfigureAwait(false);

        return entities.Select(e => new ImageFingerprintModel
        {
            Id = e.Id,
            Hash = e.Hash,
            StudentId = e.StudentId,
            UploadRecordId = e.UploadRecordId,
            ImageIndex = e.ImageIndex,
            OssPath = e.OssPath,
            CreatedAt = e.CreatedAt
        }).ToList();
    }

    public async Task RemoveByUploadRecordIdAsync(Guid uploadRecordId)
    {
        var entities = await _dbContext.Set<ImageFingerprintEntity>()
            .Where(f => f.UploadRecordId == uploadRecordId)
            .ToListAsync().ConfigureAwait(false);
        _dbContext.Set<ImageFingerprintEntity>().RemoveRange(entities);
    }

    public async Task RemoveByOssPathAsync(string ossPath)
    {
        var entities = await _dbContext.Set<ImageFingerprintEntity>()
            .Where(f => f.OssPath == ossPath)
            .ToListAsync().ConfigureAwait(false);
        _dbContext.Set<ImageFingerprintEntity>().RemoveRange(entities);
    }

    public async Task RemoveByUploadRecordAndOssPathAsync(Guid uploadRecordId, string ossPath)
    {
        var entities = await _dbContext.Set<ImageFingerprintEntity>()
            .Where(f => f.UploadRecordId == uploadRecordId && f.OssPath == ossPath)
            .ToListAsync().ConfigureAwait(false);
        _dbContext.Set<ImageFingerprintEntity>().RemoveRange(entities);
    }

    public async Task<bool> ExistsByOssPathAsync(string ossPath)
    {
        return await _dbContext.Set<ImageFingerprintEntity>()
            .AnyAsync(f => f.OssPath == ossPath).ConfigureAwait(false);
    }

    public async Task<List<string>> GetAllOssPathsAsync()
    {
        return await _dbContext.Set<ImageFingerprintEntity>()
            .Select(f => f.OssPath)
            .Distinct()
            .ToListAsync().ConfigureAwait(false);
    }

    public async Task<List<ImageFingerprintModel>> GetOrphanedAsync(int batchSize, Guid? afterId = null)
    {
        // Keyset order: a kept orphan still matches, so a reconciliation pass must be able to
        // continue after it instead of reading the same first batch forever.
        var entities = await _dbContext.Set<ImageFingerprintEntity>()
            .Where(f => f.UploadRecordId == null && (afterId == null || f.Id > afterId))
            .OrderBy(f => f.Id)
            .Take(batchSize)
            .ToListAsync().ConfigureAwait(false);

        return entities.Select(e => new ImageFingerprintModel
        {
            Id = e.Id,
            Hash = e.Hash,
            StudentId = e.StudentId,
            UploadRecordId = e.UploadRecordId,
            ImageIndex = e.ImageIndex,
            OssPath = e.OssPath,
            CreatedAt = e.CreatedAt
        }).ToList();
    }

    public async Task UpdateOssPathAsync(string oldPath, string newPath)
    {
        var entities = await _dbContext.Set<ImageFingerprintEntity>()
            .Where(f => f.OssPath == oldPath)
            .ToListAsync().ConfigureAwait(false);

        foreach (var entity in entities)
        {
            entity.OssPath = newPath;
        }
    }

    // Legacy rows written by the pre-IKJFES fallback hold Guid.NewGuid().ToString()
    // (36 chars, hyphens at the fixed Guid D-format positions) instead of a real
    // SHA-256 hex (64 lowercase chars). The hyphen positions are part of the Guid
    // D-format so they translate to SQL; Guid.TryParse is applied in memory as the
    // exact final guard.
    public async Task<List<ImageFingerprintModel>> GetSyntheticHashRowsAsync(int batchSize)
    {
        var entities = await _dbContext.Set<ImageFingerprintEntity>()
            .Where(f => f.Hash.Length == 36
                && f.Hash.Substring(8, 1) == "-"
                && f.Hash.Substring(13, 1) == "-"
                && f.Hash.Substring(18, 1) == "-"
                && f.Hash.Substring(23, 1) == "-")
            .Take(batchSize)
            .ToListAsync().ConfigureAwait(false);

        return entities
            .Where(e => Guid.TryParse(e.Hash, out _))
            .Select(e => new ImageFingerprintModel
            {
                Id = e.Id,
                Hash = e.Hash,
                StudentId = e.StudentId,
                UploadRecordId = e.UploadRecordId,
                ImageIndex = e.ImageIndex,
                OssPath = e.OssPath,
                CreatedAt = e.CreatedAt
            }).ToList();
    }

    public async Task UpdateHashAsync(Guid id, string hash)
    {
        var entity = await _dbContext.Set<ImageFingerprintEntity>()
            .FirstOrDefaultAsync(f => f.Id == id).ConfigureAwait(false);
        if (entity != null)
        {
            entity.Hash = hash;
        }
    }

    public async Task RemoveByIdAsync(Guid id)
    {
        var entity = await _dbContext.Set<ImageFingerprintEntity>()
            .FirstOrDefaultAsync(f => f.Id == id).ConfigureAwait(false);
        if (entity != null)
        {
            _dbContext.Set<ImageFingerprintEntity>().Remove(entity);
        }
    }
}
