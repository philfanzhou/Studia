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

public class HomeworkAssignmentImageTests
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
    public async Task HomeworkImageUsesStreamingReaderAndForwardsRequestCancellation()
    {
        var key = $"uploads/homework/{_homework:D}/{_student:D}/sample.jpg";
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
        var result = await Invoke("GetHomeworkImageContent", key, _storage.Object, http);
        Assert.Equal(0, output.Length);
        await result.ExecuteAsync(http);
        Assert.Equal(data.LongLength, http.Response.ContentLength);
        Assert.Equal("image/jpeg", http.Response.ContentType);
        Assert.Equal(data, output.ToArray());
        _storage.Verify(x => x.DownloadAsync(It.IsAny<string>()), Times.Never);
    }

    private readonly Guid _homework = Guid.NewGuid(), _student = Guid.NewGuid();
    private readonly Mock<IOssService> _storage = new();
    private string PathFor(Guid part) => $"uploads/homework_assignments/{_homework:D}/{_student:D}/{part:N}.jpg";
    private static async Task<IResult> Invoke(string method, params object[] args) =>
        await (Task<IResult>)typeof(OssHttpEndpoints).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args)!;

    [Fact]
    public async Task RepracticePageRequiresWorkerKeyAndExactPromotedPart()
    {
        var key = Guid.NewGuid().ToString("N");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["Repractice:WorkerKey"] = key }).Build();
        var http = new DefaultHttpContext();
        var part = Guid.NewGuid();
        var path = $"uploads/homework/{_homework:D}/{_student:D}/{part:N}.jpg";
        var denied = await Invoke("RepracticePage", _homework, _student, part, http, config, _storage.Object);
        Assert.Equal(401, ((IStatusCodeHttpResult)denied).StatusCode);
        _storage.VerifyNoOtherCalls();
        http.Request.Headers.Authorization = $"Bearer {key}";
        var missing = await Invoke("RepracticePage", _homework, _student, part, http, config, _storage.Object);
        Assert.Equal(404, ((IStatusCodeHttpResult)missing).StatusCode);
        _storage.Verify(s => s.ObjectExistsAsync(path), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_CleansAllImagesAndThumbnails_ReportsStorageFailures(bool fail)
    {
        var paths = new List<string> { PathFor(Guid.NewGuid()), PathFor(Guid.NewGuid()) };
        _storage.Setup(s => s.DeleteIfExistsAsync(It.IsAny<string>())).ReturnsAsync(true);
        if (fail) _storage.Setup(s => s.DeleteIfExistsAsync(paths[1])).ReturnsAsync(false);
        var result = await Invoke("DeleteAssignmentImages", new HomeworkImagesRequest
            { HomeworkId = _homework.ToString(), StudentId = _student.ToString(), ImagePaths = paths }, _storage.Object);
        Assert.Equal(fail ? 500 : 200, ((IStatusCodeHttpResult)result).StatusCode);
        foreach (var path in paths)
        {
            _storage.Verify(s => s.DeleteIfExistsAsync(path), Times.Once);
            foreach (var thumbnail in ThumbnailHelper.GetAllThumbnailPaths(path))
                _storage.Verify(s => s.DeleteIfExistsAsync(thumbnail), Times.Once);
        }
        if (!fail) foreach (var path in paths)
            _storage.Verify(s => s.DeleteIfExistsAsync($"uploads/staging/{System.IO.Path.GetFileNameWithoutExtension(path)}/upload.jpg"), Times.Once);
    }

    [Theory]
    [InlineData("submission")]
    [InlineData("another-homework")]
    [InlineData("traversal")]
    [InlineData("newline")]
    public async Task Delete_RejectsPathsOutsideAssignmentScopeBeforeTouchingStorage(string kind)
    {
        var path = PathFor(Guid.NewGuid());
        path = kind switch { "newline" => path + "\n", "submission" => path.Replace("homework_assignments", "homework"),
            "another-homework" => path.Replace(_homework.ToString(), Guid.NewGuid().ToString()), _ => path + "/../other.jpg" };
        var result = await Invoke("DeleteAssignmentImages", new HomeworkImagesRequest
            { HomeworkId = _homework.ToString(), StudentId = _student.ToString(), ImagePaths = new() { path } }, _storage.Object);
        Assert.Equal(400, ((IStatusCodeHttpResult)result).StatusCode);
        _storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task LocalStorage_DeletesActualFilesAndAllowsRetryWhenThumbnailsAreAbsent()
    {
        var root = Path.Combine(Path.GetTempPath(), "homework-attachment-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            IOssService storage = new LocalFileOssService(root);
            var part = Guid.NewGuid();
            var path = PathFor(part);
            var staging = $"uploads/staging/{part:N}/upload.jpg";
            foreach (var file in new[] { path, staging, ThumbnailHelper.GetAllThumbnailPaths(path).First() })
            {
                var full = Path.Combine(root, file);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await File.WriteAllBytesAsync(full, new byte[] { 1, 2, 3 });
            }
            var request = new HomeworkImagesRequest { HomeworkId = _homework.ToString(), StudentId = _student.ToString(), ImagePaths = new() { path } };
            for (var attempt = 0; attempt < 2; attempt++)
                Assert.Equal(200, ((IStatusCodeHttpResult)await Invoke("DeleteAssignmentImages", request, storage)).StatusCode);
            Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Promotion_UsesSeparatePrefix_AndRetainsStagingForSaveRetries()
    {
        var parts = new List<string> { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N") };
        _storage.Setup(s => s.ObjectExistsAsync(It.IsAny<string>())).ReturnsAsync((string path) => path.StartsWith("uploads/staging/"));
        var result = await Invoke("PromoteAssignmentImages", new PromoteHomeworkImagesRequest
            { HomeworkId = _homework.ToString(), StudentId = _student.ToString(), PartIds = parts }, _storage.Object, NullLoggerFactory.Instance);
        Assert.Equal(200, ((IStatusCodeHttpResult)result).StatusCode);
        foreach (var part in parts)
            _storage.Verify(s => s.CopyObjectAsync($"uploads/staging/{part}/upload.jpg", PathFor(Guid.ParseExact(part, "N"))), Times.Once);
        _storage.Verify(s => s.DeleteAsync(It.IsAny<string>()), Times.Never);
    }
}
