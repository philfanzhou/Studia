using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Database.Repositories;

public class StudentUserMappingRepository : IStudentUserMappingRepository
{
    private readonly StudentDbContext _dbContext;

    public StudentUserMappingRepository(StudentDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(StudentUserMappingModel model)
    {
        var entity = new StudentUserMappingEntity
        {
            StudentId = model.StudentId,
            UserId = model.UserId,
            IsDefault = model.IsDefault
        };
        await _dbContext.StudentUserMappings.AddAsync(entity).ConfigureAwait(false);
    }

    public async Task AddRangeAsync(List<StudentUserMappingModel> models)
    {
        var entities = models.Select(m => new StudentUserMappingEntity
        {
            StudentId = m.StudentId,
            UserId = m.UserId,
            IsDefault = m.IsDefault
        }).ToList();
        await _dbContext.StudentUserMappings.AddRangeAsync(entities).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAsync(Guid studentId, string userId)
    {
        var entity = await _dbContext.StudentUserMappings
            .FirstOrDefaultAsync(m => m.StudentId == studentId && m.UserId == userId).ConfigureAwait(false);
        if (entity == null) return false;

        _dbContext.StudentUserMappings.Remove(entity);
        return true;
    }

    public async Task<List<StudentUserMappingModel>> GetByStudentIdAsync(Guid studentId)
    {
        var entities = await _dbContext.StudentUserMappings
            .Where(m => m.StudentId == studentId)
            .ToListAsync().ConfigureAwait(false);

        return entities.Select(e => new StudentUserMappingModel
        {
            StudentId = e.StudentId,
            UserId = e.UserId,
            IsDefault = e.IsDefault
        }).ToList();
    }

    public async Task<List<StudentUserMappingModel>> GetByUserIdAsync(string userId)
    {
        var entities = await _dbContext.StudentUserMappings
            .Where(m => m.UserId == userId)
            .OrderByDescending(m => m.IsDefault)
            .ThenBy(m => m.StudentId)
            .ToListAsync().ConfigureAwait(false);

        return entities.Select(e => new StudentUserMappingModel
        {
            StudentId = e.StudentId,
            UserId = e.UserId,
            IsDefault = e.IsDefault
        }).ToList();
    }

    public async Task<bool> ExistsAsync(Guid studentId, string userId)
    {
        return await _dbContext.StudentUserMappings
            .AnyAsync(m => m.StudentId == studentId && m.UserId == userId).ConfigureAwait(false);
    }

    public async Task<int> CountByStudentIdAsync(Guid studentId)
    {
        return await _dbContext.StudentUserMappings
            .CountAsync(m => m.StudentId == studentId).ConfigureAwait(false);
    }

    public async Task DeleteByStudentIdAsync(Guid studentId)
    {
        var entities = await _dbContext.StudentUserMappings
            .Where(m => m.StudentId == studentId)
            .ToListAsync().ConfigureAwait(false);

        _dbContext.StudentUserMappings.RemoveRange(entities);
    }

    public async Task SetDefaultAsync(Guid studentId, string userId)
    {
        var entity = await _dbContext.StudentUserMappings
            .FirstOrDefaultAsync(m => m.StudentId == studentId && m.UserId == userId).ConfigureAwait(false);
        if (entity != null)
        {
            entity.IsDefault = true;
        }
    }

    public async Task ClearDefaultByUserIdAsync(string userId)
    {
        var entities = await _dbContext.StudentUserMappings
            .Where(m => m.UserId == userId && m.IsDefault)
            .ToListAsync().ConfigureAwait(false);

        foreach (var entity in entities)
        {
            entity.IsDefault = false;
        }
    }

}
