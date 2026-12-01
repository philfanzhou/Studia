using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ruoyu.Study.Student.Database.Entities;

/// <summary>
/// 学生开放学科实体
/// </summary>
[Table("student_open_subjects")]
public class StudentOpenSubjectEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// 学生ID
    /// </summary>
    [Column("student_id")]
    public Guid StudentId { get; set; }

    /// <summary>
    /// 学科（枚举值）
    /// </summary>
    [Column("subject")]
    public int Subject { get; set; }

    /// <summary>
    /// 开放开始日期
    /// </summary>
    [Column("open_start_date")]
    public DateOnly OpenStartDate { get; set; }

    /// <summary>
    /// 开放结束日期，NULL表示永久有效
    /// </summary>
    [Column("open_end_date")]
    public DateOnly? OpenEndDate { get; set; }

    /// <summary>
    /// 创建时间
    /// </summary>
    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// 更新时间
    /// </summary>
    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// 导航属性：关联的学生档案
    /// </summary>
    public StudentProfileEntity Student { get; set; } = null!;
}