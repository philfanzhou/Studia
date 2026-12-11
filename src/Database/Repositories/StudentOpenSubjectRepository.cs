using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Database.Repositories;

public class StudentOpenSubjectRepository : IStudentOpenSubjectRepository
{
    private readonly StudentDbContext _dbContext;

    public StudentOpenSubjectRepository(StudentDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<List<StudentOpenSubjectModel>> GetByStudentIdAsync(Guid studentId)
    {
        return await ReadAsync(_dbContext.StudentOpenSubjects
            .Where(e => e.StudentId == studentId)).ConfigureAwait(false);
    }

    public async Task<List<StudentOpenSubjectModel>> GetActiveByStudentIdAsync(Guid studentId, DateOnly currentDate)
    {
        return await ReadAsync(_dbContext.StudentOpenSubjects
            .Where(e => e.StudentId == studentId)
            .Where(e => e.OpenStartDate <= currentDate)
            .Where(e => e.OpenEndDate == null || e.OpenEndDate >= currentDate)).ConfigureAwait(false);
    }

    // One read path for the subject lists: same ordering and same mapping.
    private async Task<List<StudentOpenSubjectModel>> ReadAsync(IQueryable<StudentOpenSubjectEntity> query)
    {
        var entities = await query
            .OrderBy(e => e.Subject)
            .ToListAsync().ConfigureAwait(false);

        return entities.Select(ToModel).ToList();
    }

    public async Task UpsertBatchAsync(Guid studentId, List<StudentOpenSubjectModel> subjects)
    {
        // 删除现有记录
        var existingEntities = await _dbContext.StudentOpenSubjects
            .Where(e => e.StudentId == studentId)
            .ToListAsync().ConfigureAwait(false);
        _dbContext.StudentOpenSubjects.RemoveRange(existingEntities);

        // 插入新记录
        var newEntities = subjects.Select(s => new StudentOpenSubjectEntity
        {
            Id = s.Id == Guid.Empty ? Guid.NewGuid() : s.Id,
            StudentId = studentId,
            Subject = s.Subject,
            OpenStartDate = s.OpenStartDate,
            OpenEndDate = s.OpenEndDate,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        }).ToList();

        await _dbContext.StudentOpenSubjects.AddRangeAsync(newEntities).ConfigureAwait(false);
    }

    public async Task DeleteByStudentIdAsync(Guid studentId)
    {
        var entities = await _dbContext.StudentOpenSubjects
            .Where(e => e.StudentId == studentId)
            .ToListAsync().ConfigureAwait(false);
        _dbContext.StudentOpenSubjects.RemoveRange(entities);
    }

    private static StudentOpenSubjectModel ToModel(StudentOpenSubjectEntity entity) => new()
    {
        Id = entity.Id,
        StudentId = entity.StudentId,
        Subject = entity.Subject,
        OpenStartDate = entity.OpenStartDate,
        OpenEndDate = entity.OpenEndDate,
        CreatedAt = entity.CreatedAt,
        UpdatedAt = entity.UpdatedAt
    };
}
