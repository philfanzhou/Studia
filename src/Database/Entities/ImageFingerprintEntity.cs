using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ruoyu.Study.Student.Database.Entities;

[Table("image_fingerprint")]
public class ImageFingerprintEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("hash")]
    [Required]
    [MaxLength(64)]
    public string Hash { get; set; } = string.Empty;

    [Column("student_id")]
    [Required]
    [MaxLength(36)]
    public string StudentId { get; set; } = string.Empty;

    [Column("upload_record_id")]
    public Guid? UploadRecordId { get; set; }

    [Column("image_index")]
    public int ImageIndex { get; set; }

    [Column("oss_path")]
    [Required]
    public string OssPath { get; set; } = string.Empty;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [ForeignKey("UploadRecordId")]
    public virtual ImageUploadRecordEntity? UploadRecord { get; set; }
}
