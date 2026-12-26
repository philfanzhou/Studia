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

        return ToModel(entity);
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
        var query = _dbContext.StudentProfiles.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(nameFilter))
            query = query.Where(s => s.Name.Contains(nameFilter));

        if (gradeFilter.HasValue)
            query = query.Where(s => s.Grade == (int)gradeFilter.Value);

        var totalCount = await query.CountAsync().ConfigureAwait(false);

        var items = await query
            .OrderByDescending(s => s.CreatedAt).ThenBy(s => s.Id)
            .Skip(PageOffset.FromPage(page, pageSize))
            .Take(pageSize)
            .Select(s => new StudentProfileModel
            {
                Id = s.Id,
                Name = s.Name,
                Grade = (Grade)s.Grade,
                CreatedAt = s.CreatedAt,
                UpdatedAt = s.UpdatedAt,
                UserIds = _dbContext.StudentUserMappings.Where(link => link.StudentId == s.Id)
                    .Select(link => link.UserId).ToList()
            }).ToListAsync().ConfigureAwait(false);

        return (items, totalCount);
    }

    // Every read path returns the same profile fields.
    private static StudentProfileModel ToModel(StudentProfileEntity entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        Grade = (Grade)entity.Grade,
        CreatedAt = entity.CreatedAt,
        UpdatedAt = entity.UpdatedAt
    };
}
