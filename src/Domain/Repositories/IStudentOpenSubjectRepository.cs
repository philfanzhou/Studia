using Ruoyu.Study.Student.Domain.Models;

namespace Ruoyu.Study.Student.Domain.Repositories;

/// <summary>
/// 学生开放学科仓储接口
/// </summary>
public interface IStudentOpenSubjectRepository
{
    /// <summary>
    /// 根据学生ID获取所有开放学科
    /// </summary>
    Task<List<StudentOpenSubjectModel>> GetByStudentIdAsync(Guid studentId);

    /// <summary>
    /// 根据学生ID获取当前有效的开放学科
    /// </summary>
    Task<List<StudentOpenSubjectModel>> GetActiveByStudentIdAsync(Guid studentId, DateOnly currentDate);

    /// <summary>
    /// 批量插入或更新学科
    /// </summary>
    Task UpsertBatchAsync(Guid studentId, List<StudentOpenSubjectModel> subjects);

    /// <summary>
    /// 删除学生所有开放学科
    /// </summary>
    Task DeleteByStudentIdAsync(Guid studentId);

}
