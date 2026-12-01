namespace Ruoyu.Study.Student.Domain.Models;

/// <summary>
/// 学生开放学科领域模型
/// </summary>
public class StudentOpenSubjectModel
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid StudentId { get; set; }

    public int Subject { get; set; }

    public DateOnly OpenStartDate { get; set; }

    public DateOnly? OpenEndDate { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// 检查在指定日期是否有效
    /// </summary>
    public bool IsActiveOn(DateOnly date)
    {
        return date >= OpenStartDate && (OpenEndDate == null || date <= OpenEndDate.Value);
    }
}