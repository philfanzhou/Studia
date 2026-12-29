using Minio;
using Minio.DataModel;
using Minio.DataModel.Args;
using Minio.Exceptions;
using Moq;
using Ruoyu.Study.Common.Oss;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class S3MetadataTests
{
    private readonly Mock<IMinioClient> _client = new(MockBehavior.Strict);
    private Task<long?> Probe() => S3OssService.ProbeLengthAsync(_client.Object, "images", "uploads/a.jpg", default);

    [Fact]
    public async Task OnlyAnAbsentKeyInAnExistingBucketReturnsNull()
    {
        _client.Setup(c => c.StatObjectAsync(It.IsAny<StatObjectArgs>(), default))
            .ThrowsAsync(new ObjectNotFoundException());
        _client.SetupSequence(c => c.BucketExistsAsync(It.IsAny<BucketExistsArgs>(), default))
            .ReturnsAsync(false).ReturnsAsync(true);
        await Assert.ThrowsAsync<IOException>(Probe);
        Assert.Null(await Probe());
    }

    [Fact]
    public async Task AccessDenialTimeoutAndCancellationAreNotAbsence()
    {
        foreach (var failure in new Exception[] { new UnauthorizedAccessException(), new TimeoutException(),
            new OperationCanceledException(), new IOException() })
        {
            _client.Setup(c => c.StatObjectAsync(It.IsAny<StatObjectArgs>(), default)).ThrowsAsync(failure);
            Assert.Same(failure, await Record.ExceptionAsync(Probe));
        }
    }

    [Fact]
    public async Task AnEmptyObjectStillExists()
    {
        _client.Setup(c => c.StatObjectAsync(It.IsAny<StatObjectArgs>(), default)).ReturnsAsync(ObjectStat.FromResponseHeaders(
            "uploads/a.jpg", new Dictionary<string, string> { ["Content-Length"] = "0" }));
        Assert.Equal(0L, await Probe());
    }
}
