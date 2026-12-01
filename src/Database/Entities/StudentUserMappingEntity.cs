using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ruoyu.Study.Student.Database.Entities;

[Table("student_user_mapping")]
public class StudentUserMappingEntity
{
    [Key]
    [Column("student_id", Order = 0)]
    public Guid StudentId { get; set; }

    [Key]
    [Column("user_id", Order = 1)]
    [Required]
    [MaxLength(36)]
    public string UserId { get; set; } = string.Empty;

    [Column("is_default")]
    public bool IsDefault { get; set; } = false;

    [ForeignKey("StudentId")]
    public StudentProfileEntity Student { get; set; } = null!;
}
