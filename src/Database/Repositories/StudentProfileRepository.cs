using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Common.Database;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Database.Repositories;

public class StudentProfileRepository : IStudentProfileRepository
{
    private readonly StudentDbContext _dbContext;

    public StudentProfileRepository(StudentDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(StudentProfileModel model)
    {
        var entity = new StudentProfileEntity
        {
            Id = model.Id,
            Name = model.Name,
            Grade = (int)model.Grade,
            CreatedAt = model.CreatedAt,
            UpdatedAt = model.UpdatedAt
        };
        await _dbContext.StudentProfiles.AddAsync(entity).ConfigureAwait(false);
    }

    public async Task<StudentProfileModel?> GetByIdAsync(Guid id)
    {
        var entity = await _dbContext.StudentProfiles.FindAsync(id).ConfigureAwait(false);
        if (entity == null) return null;

        return new StudentProfileModel
        {
            Id = entity.Id,
            Name = entity.Name,
            Grade = (Grade)entity.Grade,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt
        };
    }

    public async Task<bool> UpdateAsync(StudentProfileModel model)
    {
        var entity = await _dbContext.StudentProfiles.FindAsync(model.Id).ConfigureAwait(false);
        if (entity == null) return false;

        entity.Name = model.Name;
        entity.Grade = (int)model.Grade;
        entity.UpdatedAt = model.UpdatedAt;
        return true;
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        var entity = await _dbContext.StudentProfiles.FindAsync(id).ConfigureAwait(false);
        if (entity == null) return false;

        _dbContext.StudentProfiles.Remove(entity);
        return true;
    }

    public async Task<(List<StudentProfileModel> Items, int TotalCount)> ListAsync(string? nameFilter, Grade? gradeFilter, int page, int pageSize)
    {
        var query = _dbContext.StudentProfiles.AsQueryable();

        if (!string.IsNullOrWhiteSpace(nameFilter))
            query = query.Where(s => s.Name.Contains(nameFilter));

        if (gradeFilter.HasValue)
            query = query.Where(s => s.Grade == (int)gradeFilter.Value);

        var totalCount = await query.CountAsync().ConfigureAwait(false);

        var entities = await query
            .OrderByDescending(s => s.CreatedAt)
            .Skip(PageOffset.FromPage(page, pageSize))
            .Take(pageSize)
            .ToListAsync().ConfigureAwait(false);

        var items = entities.Select(e => new StudentProfileModel
        {
            Id = e.Id,
            Name = e.Name,
            Grade = (Grade)e.Grade,
            CreatedAt = e.CreatedAt,
            UpdatedAt = e.UpdatedAt
        }).ToList();

        return (items, totalCount);
    }
}
