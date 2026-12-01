using System;
using System.Collections.Generic;

namespace Ruoyu.Study.Student.Domain.Models;

public class StudentProfileModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public Grade Grade { get; set; } = Grade.Unspecified;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; }
    public List<string> UserIds { get; set; } = new();
    public bool IsDefault { get; set; }
}
