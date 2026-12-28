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
        await _dbContext.StudentUserMappings.AddAsync(ToEntity(model)).ConfigureAwait(false);
    }

    public async Task AddRangeAsync(List<StudentUserMappingModel> models)
    {
        var entities = models.Select(ToEntity).ToList();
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
        var entities = await _dbContext.StudentUserMappings.AsNoTracking()
            .Where(m => m.StudentId == studentId)
            .ToListAsync().ConfigureAwait(false);

        return entities.Select(ToModel).ToList();
    }

    public Task<List<StudentProfileModel>> GetProfilesByUserIdAsync(string userId) =>
        _dbContext.StudentUserMappings.AsNoTracking()
            .Where(m => m.UserId == userId)
            .OrderByDescending(m => m.IsDefault)
            .ThenBy(m => m.StudentId)
            .Select(m => new StudentProfileModel
            {
                Id = m.StudentId,
                Name = m.Student.Name,
                Grade = (Grade)m.Student.Grade,
                CreatedAt = m.Student.CreatedAt,
                UpdatedAt = m.Student.UpdatedAt,
                IsDefault = m.IsDefault,
                UserIds = _dbContext.StudentUserMappings.Where(link => link.StudentId == m.StudentId)
                    .Select(link => link.UserId).ToList()
            }).ToListAsync();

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

    // Every read path returns the same mapping fields.
    private static StudentUserMappingModel ToModel(StudentUserMappingEntity entity) => new()
    {
        StudentId = entity.StudentId,
        UserId = entity.UserId,
        IsDefault = entity.IsDefault
    };

    // Every write path maps the same three fields onto the entity.
    private static StudentUserMappingEntity ToEntity(StudentUserMappingModel model) => new()
    {
        StudentId = model.StudentId,
        UserId = model.UserId,
        IsDefault = model.IsDefault
    };
}
