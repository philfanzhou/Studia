using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Host.Services;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>
/// Tests for SimpleImageClassifier covering the basic classification logic
/// that marks all images as type="mistake".
/// </summary>
public class SimpleImageClassifierTests
{
    private readonly SimpleImageClassifier _classifier;

    public SimpleImageClassifierTests()
    {
        _classifier = new SimpleImageClassifier();
    }

    #region ClassifyAsync - Marks All As Mistake

    [Fact]
    public async Task ClassifyAsync_WithMultipleImages_ShouldMarkAllAsMistake()
    {
        // Arrange
        var images = new List<ImagePathEntry>
        {
            new() { Path = "uploads/student-1/img1.jpg", Type = "homework" },
            new() { Path = "uploads/student-1/img2.jpg", Type = "" },
            new() { Path = "uploads/student-1/img3.jpg", Type = "unknown" }
        };

        // Act
        var result = await _classifier.ClassifyAsync("student-1", images);

        // Assert
        Assert.True(result.Success);
        Assert.Equal(3, result.ClassifiedImages.Count);
        Assert.All(result.ClassifiedImages, img => Assert.Equal("mistake", img.Type));
    }

    [Fact]
    public async Task ClassifyAsync_WithSingleImage_ShouldReturnSingleMistake()
    {
        // Arrange
        var images = new List<ImagePathEntry>
        {
            new() { Path = "uploads/student-1/single.jpg", Type = "homework" }
        };

        // Act
        var result = await _classifier.ClassifyAsync("student-1", images);

        // Assert
        Assert.True(result.Success);
        Assert.Single(result.ClassifiedImages);
        Assert.Equal("uploads/student-1/single.jpg", result.ClassifiedImages[0].Path);
        Assert.Equal("mistake", result.ClassifiedImages[0].Type);
    }

    [Fact]
    public async Task ClassifyAsync_ShouldPreserveOriginalPaths()
    {
        // Arrange
        var images = new List<ImagePathEntry>
        {
            new() { Path = "uploads/student-1/path/a.jpg", Type = "test" },
            new() { Path = "uploads/student-1/path/b.jpg", Type = "test" }
        };

        // Act
        var result = await _classifier.ClassifyAsync("student-1", images);

        // Assert
        Assert.Equal("uploads/student-1/path/a.jpg", result.ClassifiedImages[0].Path);
        Assert.Equal("uploads/student-1/path/b.jpg", result.ClassifiedImages[1].Path);
    }

    #endregion

    #region ClassifyAsync - Empty List

    [Fact]
    public async Task ClassifyAsync_WithEmptyList_ShouldReturnEmptyList()
    {
        // Arrange
        var images = new List<ImagePathEntry>();

        // Act
        var result = await _classifier.ClassifyAsync("student-1", images);

        // Assert
        Assert.True(result.Success);
        Assert.Empty(result.ClassifiedImages);
    }

    #endregion
}
