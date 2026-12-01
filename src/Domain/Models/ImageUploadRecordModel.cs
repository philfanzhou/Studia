using System;
using System.Collections.Generic;

namespace Ruoyu.Study.Student.Domain.Models;

public class ImagePathEntry
{
    public string Path { get; set; } = string.Empty;
    public string Type { get; set; } = "mistake";
}

public class ImageUploadRecordModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string StudentId { get; set; } = string.Empty;
    public int Status { get; set; }
    public List<ImagePathEntry> ImagePaths { get; set; } = new();
    public string? Comments { get; set; }
    public string? ReturnReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid ContentRevision { get; set; }
    public int Version { get; set; }
    public List<int> ImageRotations { get; set; } = new();
}
