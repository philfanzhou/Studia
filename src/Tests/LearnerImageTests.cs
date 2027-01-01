using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Service;
using Ruoyu.Study.Student.Service.Dtos;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public class LearnerImageTests
{
    private sealed class RecordingStream(byte[] bytes) : MemoryStream(bytes)
    {
        public int RequestedBufferSize { get; private set; }

        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            RequestedBufferSize = bufferSize;
            return base.CopyToAsync(destination, bufferSize, cancellationToken);
        }
    }

    [Fact]
    public async Task LearnerImageUsesStreamingReaderAndForwardsRequestCancellation()
    {
        var key = "uploads/history/sample.jpg";
        using var request = new CancellationTokenSource();
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var http = new DefaultHttpContext { RequestAborted = request.Token, RequestServices = services };
        using var output = new MemoryStream();
        http.Response.Body = output;
        var reader = _storage.As<IStreamingObjectReader>();
        var data = new byte[256 * 1024 + 1];
        data[^1] = 42;
        reader.Setup(x => x.GetLengthAsync(key, request.Token)).ReturnsAsync((long)data.Length);
        reader.Setup(x => x.ReadAsync(key, It.IsAny<Func<Stream, CancellationToken, Task>>(), request.Token))
            .Returns(async (string _, Func<Stream, CancellationToken, Task> consume, CancellationToken ct) =>
            {
                using var input = new RecordingStream(data);
                await consume(input, ct);
                Assert.InRange(input.RequestedBufferSize, 1, 64 * 1024);
            });
        var result = await (Task<IResult>)typeof(OssHttpEndpoints)
            .GetMethod("ReadJpegAsync", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { key, _storage.Object, http })!;
        Assert.Equal(0, output.Length);
        await result.ExecuteAsync(http);
        Assert.Equal(data.LongLength, http.Response.ContentLength);
        Assert.Equal("image/jpeg", http.Response.ContentType);
        Assert.Equal(data, output.ToArray());
        _storage.Verify(x => x.DownloadAsync(It.IsAny<string>()), Times.Never);
    }

    private readonly Mock<IOssService> _storage = new();

    [Theory]
    [InlineData("uploads/homework/old.jpg")]
    [InlineData("uploads/homework_assignments/old.jpg")]
    [InlineData("uploads/staging/old/upload.jpg")]
    public void CannotSignFormerHomeworkObjects(string path) =>
        Assert.False(Ruoyu.Study.Student.Domain.Services.SharedOriginalKeys.IsStudentImage(path));
}
