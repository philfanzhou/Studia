using System;

namespace Ruoyu.Study.Student.Domain.Models;

public class ImageFingerprintModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Hash { get; set; } = string.Empty;
    public string StudentId { get; set; } = string.Empty;
    public Guid? UploadRecordId { get; set; }
    public int ImageIndex { get; set; }
    public string OssPath { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class ImageExistenceResult
{
    public int ImageIndex { get; set; }
    public bool Exists { get; set; }
    public Guid UploadRecordId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
