using System;

namespace Ruoyu.Study.Student.Domain.Models;

public class StudentUserMappingModel
{
    public Guid StudentId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
}
