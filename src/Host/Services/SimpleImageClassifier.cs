using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Services;

namespace Ruoyu.Study.Student.Host.Services;

/// <summary>
/// Simple classifier that marks all images as type="mistake".
/// Used as a placeholder until the homework service integration is ready.
/// </summary>
public class SimpleImageClassifier : IImageClassifier
{
    public Task<ClassifyResult> ClassifyAsync(string studentId, List<ImagePathEntry> images, CancellationToken ct = default)
    {
        // Mark all images as "mistake" — the only supported type for now
        var classified = new List<ImagePathEntry>(images.Count);
        foreach (var img in images)
        {
            classified.Add(new ImagePathEntry
            {
                Path = img.Path,
                Type = "mistake"
            });
        }

        return Task.FromResult(new ClassifyResult
        {
            ClassifiedImages = classified,
            Success = true
        });
    }
}
