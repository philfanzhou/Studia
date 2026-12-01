using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ruoyu.Study.Student.Database.Entities;

[Table("image_upload_record")]
public class ImageUploadRecordEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("student_id")]
    [Required]
    [MaxLength(36)]
    public string StudentId { get; set; } = string.Empty;

    [Column("status")]
    public int Status { get; set; }

    [Column("image_paths")]
    [Required]
    public string ImagePaths { get; set; } = "[]";

    [Column("comments")]
    public string? Comments { get; set; }

    [Column("return_reason")]
    public string? ReturnReason { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("content_revision")]
    public Guid ContentRevision { get; set; }

    [NotMapped]
    internal Domain.Models.ImageUploadRecordModel? PendingModel { get; set; }

    [Column("version")]
    public int Version { get; set; }

    [Column("image_rotations")]
    public string ImageRotations { get; set; } = "[]"; // JSON array of rotations
}
