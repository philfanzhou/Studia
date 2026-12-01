using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Domain.Services;

/// <summary>
/// 学生开放学科领域服务
/// </summary>
public class StudentOpenSubjectDomainService
{
    private readonly IStudentOpenSubjectRepository _repository;

    public StudentOpenSubjectDomainService(IStudentOpenSubjectRepository repository)
    {
        _repository = repository;
    }

    /// <summary>
    /// 获取学生当前有效的开放学科
    /// </summary>
    public async Task<List<StudentOpenSubjectModel>> GetActiveSubjectsAsync(Guid studentId, DateOnly? currentDate = null)
    {
        var date = currentDate ?? DateOnly.FromDateTime(DateTimeOffset.UtcNow.UtcDateTime);
        return await _repository.GetActiveByStudentIdAsync(studentId, date);
    }

    /// <summary>
    /// 获取学生所有开放学科（包括已过期的）
    /// </summary>
    public async Task<List<StudentOpenSubjectModel>> GetAllSubjectsAsync(Guid studentId)
    {
        return await _repository.GetByStudentIdAsync(studentId);
    }

    /// <summary>
    /// 设置学生的开放学科
    /// </summary>
    public async Task SetStudentSubjectsAsync(Guid studentId, List<(int subject, DateOnly startDate, DateOnly? endDate)> subjects)
    {
        var models = subjects.Select(s => new StudentOpenSubjectModel
        {
            Id = Guid.NewGuid(),
            StudentId = studentId,
            Subject = s.subject,
            OpenStartDate = s.startDate,
            OpenEndDate = s.endDate,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        }).ToList();

        await _repository.UpsertBatchAsync(studentId, models);
    }

    /// <summary>
    /// 清空学生的所有开放学科
    /// </summary>
    public async Task ClearStudentSubjectsAsync(Guid studentId)
    {
        await _repository.DeleteByStudentIdAsync(studentId);
    }

    /// <summary>
    /// 检查学生对指定学科是否有当前有效的权限
    /// </summary>
    public async Task<bool> HasActiveSubjectAsync(Guid studentId, int subject)
    {
        var currentDate = DateOnly.FromDateTime(DateTimeOffset.UtcNow.UtcDateTime);
        var activeSubjects = await _repository.GetActiveByStudentIdAsync(studentId, currentDate);
        return activeSubjects.Any(s => s.Subject == subject);
    }
}