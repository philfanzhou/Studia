using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ruoyu.Study.Student.Domain.Models;

namespace Ruoyu.Study.Student.Domain.Services;

public interface IImageClassifier
{
    Task<ClassifyResult> ClassifyAsync(string studentId, List<ImagePathEntry> images, CancellationToken ct = default);
}

public class ClassifyResult
{
    public List<ImagePathEntry> ClassifiedImages { get; set; } = new();
    public bool Success { get; set; }
}
