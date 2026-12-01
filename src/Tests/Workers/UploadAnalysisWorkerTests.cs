using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Host.Services;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public class ImageClassificationWorkerTests
{
    [Fact]
    public async Task ProcessRecord_ShouldMarkAllImagesAsMistakeType()
    {
        await using var fixture = new WorkerFixture(CreateClassifier().Object);
        var record = await fixture.SeedRecordAsync(new List<string>
        {
            "uploads/student-1/2026/06/02/record/upload_0.jpg",
            "uploads/student-1/2026/06/02/record/upload_1.jpg"
        });
        await fixture.ProcessAsync(record.Id);
        var loaded = await fixture.ReadAsync(record.Id);
        Assert.NotNull(loaded);
        Assert.Equal(2, loaded.ImagePaths.Count);
        Assert.All(loaded.ImagePaths, entry => Assert.Equal("mistake", entry.Type));
    }

    [Fact]
    public async Task ProcessRecord_ShouldSetStatusToProcessing()
    {
        await using var fixture = new WorkerFixture(CreateClassifier().Object);
        var record = await fixture.SeedRecordAsync(new List<string> { "uploads/student-1/2026/06/02/record/upload_0.jpg" });
        Assert.Equal((int)UploadStatus.Pending, record.Status);
        await fixture.ProcessAsync(record.Id);
        var loaded = await fixture.ReadAsync(record.Id);
        Assert.NotNull(loaded);
        Assert.Equal((int)UploadStatus.Processing, loaded.Status);
    }

    [Fact]
    public async Task ProcessRecord_WhenStatusIsNotPending_ShouldSkip()
    {
        var classifier = CreateClassifier();
        await using var fixture = new WorkerFixture(classifier.Object);
        var record = await fixture.SeedRecordAsync(new List<string> { "uploads/student-1/2026/06/02/record/upload_0.jpg" }, UploadStatus.Returned);
        await fixture.ProcessAsync(record.Id);
        var loaded = await fixture.ReadAsync(record.Id);
        Assert.NotNull(loaded);
        Assert.Equal((int)UploadStatus.Returned, loaded.Status);
        classifier.Verify(x => x.ClassifyAsync("student-1", It.IsAny<List<ImagePathEntry>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProcessRecord_WhenClassifierThrows_ShouldLogAndNotSetFailedStatus()
    {
        var classifier = new Mock<IImageClassifier>();
        var error = new InvalidOperationException("Classifier service down");
        classifier.Setup(x => x.ClassifyAsync(It.IsAny<string>(), It.IsAny<List<ImagePathEntry>>(), It.IsAny<CancellationToken>())).ThrowsAsync(error);
        await using var fixture = new WorkerFixture(classifier.Object);
        var record = await fixture.SeedRecordAsync(new List<string> { "uploads/student-1/2026/06/02/record/upload_0.jpg" });
        await fixture.ProcessAsync(record.Id);
        var loaded = await fixture.ReadAsync(record.Id);
        Assert.NotNull(loaded);
        Assert.Equal((int)UploadStatus.Processing, loaded.Status);
        classifier.Verify(x => x.ClassifyAsync("student-1", It.IsAny<List<ImagePathEntry>>(), It.IsAny<CancellationToken>()), Times.Once);
        fixture.Logger.Verify(x => x.Log(LogLevel.Error, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("Failed to classify upload record")),
            error, It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public async Task ProcessRecord_WhenNoImages_ShouldMarkAsProcessing()
    {
        var classifier = CreateClassifier();
        await using var fixture = new WorkerFixture(classifier.Object);
        var record = await fixture.SeedRecordAsync(new List<string>());
        await fixture.ProcessAsync(record.Id);
        var loaded = await fixture.ReadAsync(record.Id);
        Assert.NotNull(loaded);
        Assert.Equal((int)UploadStatus.Processing, loaded.Status);
        classifier.Verify(x => x.ClassifyAsync(It.IsAny<string>(), It.IsAny<List<ImagePathEntry>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProcessRecord_DatabaseOperationOverlapsObserver_UsesIndependentContextsAndCommittedValues()
    {
        await using var fixture = new WorkerFixture(CreateClassifier().Object, holdDatabaseOperation: true);
        var record = await fixture.SeedRecordAsync(new List<string> { "upload.jpg" });
        await fixture.StartAsync();
        await fixture.DatabaseEntered.Task.WaitAsync(WorkerFixture.Timeout);
        try
        {
            var contexts = fixture.WorkerContexts.ToArray();
            Assert.Equal(2, contexts.Length);
            Assert.NotSame(contexts[0], contexts[1]);
            // The processing context holds EF's real concurrency detector. The old
            // shared-context observer fails deterministically on another async flow.
            var concurrencyError = await Assert.ThrowsAsync<InvalidOperationException>(() => contexts[1].ImageUploadRecords.AsNoTracking().SingleAsync(x => x.Id == record.Id));
            Assert.Contains("A second operation was started", concurrencyError.Message);
            var beforeCommit = await fixture.ReadAsync(record.Id);
            Assert.NotNull(beforeCommit);
            Assert.Equal((int)UploadStatus.Pending, beforeCommit.Status);
            Assert.DoesNotContain(fixture.LastObserverContext, contexts);
            fixture.ReleaseDatabase();
            await fixture.RecordProcessed.Task.WaitAsync(WorkerFixture.Timeout);
            var afterCommit = await fixture.ReadAsync(record.Id);
            Assert.NotNull(afterCommit);
            Assert.Equal((int)UploadStatus.Processing, afterCommit.Status);
            Assert.Equal("mistake", Assert.Single(afterCommit.ImagePaths).Type);
        }
        finally
        {
            await fixture.StopAsync();
        }
        Assert.True(fixture.ExecuteCompletedBeforeDisposal);
        Assert.All(fixture.WorkerContexts, context => Assert.True(context.Disposed));
        await using var other = new WorkerFixture(CreateClassifier().Object);
        Assert.Null(await other.ReadAsync(record.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessRecord_ObservationFailsOrTimesOut_FinallyWaitsForActualWorkerShutdown(bool timeout)
    {
        var entered = NewSignal();
        var classifier = new Mock<IImageClassifier>();
        classifier.Setup(x => x.ClassifyAsync(It.IsAny<string>(), It.IsAny<List<ImagePathEntry>>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, List<ImagePathEntry> _, CancellationToken token) =>
            {
                entered.TrySetResult();
                await Task.Delay(System.Threading.Timeout.Infinite, token);
                return new ClassifyResult { Success = true };
            });
        var fixture = new WorkerFixture(classifier.Object);
        var record = await fixture.SeedRecordAsync(new List<string> { "upload.jpg" });
        try
        {
            var failure = await Record.ExceptionAsync(async () =>
            {
                try
                {
                    await fixture.StartAsync();
                    await entered.Task.WaitAsync(WorkerFixture.Timeout);
                    if (timeout)
                    {
                        // An already-expired observation deadline is deterministic;
                        // no delay or lucky scheduling decides this cleanup path.
                        await fixture.RecordProcessed.Task.WaitAsync(TimeSpan.Zero);
                    }
                    else
                    {
                        Assert.Fail("Controlled observation assertion failure");
                    }
                }
                finally
                {
                    await fixture.StopAsync();
                }
            });
            Assert.NotNull(failure);
            if (timeout) Assert.IsType<TimeoutException>(failure);
            else Assert.IsAssignableFrom<Xunit.Sdk.XunitException>(failure);
            Assert.True(fixture.ExecuteCompletedBeforeDisposal);
            Assert.True(fixture.Worker.ExecuteTask!.IsCompleted);
            Assert.All(fixture.WorkerContexts, context => Assert.True(context.Disposed));
            var loaded = await fixture.ReadAsync(record.Id);
            Assert.NotNull(loaded);
            Assert.Equal((int)UploadStatus.Processing, loaded.Status);
        }
        finally
        {
            await fixture.DisposeAsync();
        }
        Assert.True(fixture.ProviderDisposedAfterExecuteCompleted);
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Mock<IImageClassifier> CreateClassifier()
    {
        var mock = new Mock<IImageClassifier>();
        mock.Setup(x => x.ClassifyAsync(It.IsAny<string>(), It.IsAny<List<ImagePathEntry>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, List<ImagePathEntry> images, CancellationToken _) => new ClassifyResult
            {
                ClassifiedImages = images.Select(img => new ImagePathEntry { Path = img.Path, Type = "mistake" }).ToList(),
                Success = true
            });
        return mock;
    }

    private sealed class WorkerFixture : IAsyncDisposable
    {
        internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
        private readonly DbContextOptions<StudentDbContext> _options;
        private readonly ServiceProvider _provider;
        private readonly UploadAnalysisQueue _queue = new();
        private readonly CancellationTokenSource _workerCancellation = new();
        private readonly TaskCompletionSource _releaseDatabase = NewSignal();
        private readonly bool _holdDatabaseOperation;
        private int _scopeCount;
        private bool _stopped;
        private bool _disposed;
        internal TaskCompletionSource DatabaseEntered { get; } = NewSignal();
        internal TaskCompletionSource RecordProcessed { get; } = NewSignal();
        internal ConcurrentQueue<WorkerContext> WorkerContexts { get; } = new();
        internal StudentDbContext? LastObserverContext { get; private set; }
        internal Mock<ILogger<ImageClassificationWorker>> Logger { get; } = new();
        internal ImageClassificationWorker Worker { get; }
        internal bool ExecuteCompletedBeforeDisposal { get; private set; }
        internal bool ProviderDisposedAfterExecuteCompleted { get; private set; }

        internal WorkerFixture(IImageClassifier classifier, bool holdDatabaseOperation = false)
        {
            _holdDatabaseOperation = holdDatabaseOperation;
            _options = new DbContextOptionsBuilder<StudentDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString(), new InMemoryDatabaseRoot()).Options;
            var services = new ServiceCollection();
            services.AddScoped<StudentDbContext>(_ =>
            {
                var scopeNumber = Interlocked.Increment(ref _scopeCount);
                var context = new WorkerContext(_options, scopeNumber == 2 && _holdDatabaseOperation,
                    DatabaseEntered, _releaseDatabase, () =>
                    {
                        if (scopeNumber == 2) RecordProcessed.TrySetResult();
                    });
                WorkerContexts.Enqueue(context);
                return context;
            });
            services.AddScoped<IImageUploadRecordRepository, ImageUploadRecordRepository>();
            services.AddScoped<IUnitOfWork, UnitOfWork>();
            services.AddSingleton(classifier);
            _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            Worker = new ImageClassificationWorker(_provider, _queue, Logger.Object);
        }

        internal async Task<ImageUploadRecordModel> SeedRecordAsync(List<string> paths, UploadStatus status = UploadStatus.Pending)
        {
            await using var context = new StudentDbContext(_options);
            await context.Database.EnsureCreatedAsync();
            var record = new ImageUploadRecordModel
            {
                Id = Guid.NewGuid(), StudentId = "student-1", Status = (int)status,
                ImagePaths = paths.Select(path => new ImagePathEntry { Path = path, Type = "unclassified" }).ToList(),
                ImageRotations = new List<int>(), CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.SeedUploadAsync(record);
            await new UnitOfWork(context).SaveChangesAsync();
            return record;
        }

        internal async Task<ImageUploadRecordModel?> ReadAsync(Guid id)
        {
            // A new context prevents FindAsync's tracked entities from masquerading
            // as values committed by the independent background scope.
            await using var context = new StudentDbContext(_options);
            LastObserverContext = context;
            return await new ImageUploadRecordRepository(context).GetByIdAsync(id);
        }

        internal Task StartAsync() => Task.Run(() => Worker.StartAsync(_workerCancellation.Token));

        internal async Task ProcessAsync(Guid id)
        {
            try
            {
                // Recovery enqueues Pending records; Returned records are explicitly
                // queued to exercise the actual dequeue-and-skip path.
                var record = await ReadAsync(id);
                if (record?.Status != (int)UploadStatus.Pending) _queue.Enqueue(id);
                await StartAsync();
                // Scope disposal follows all saves, classification and error logging,
                // rather than the early Processing status before classification.
                await RecordProcessed.Task.WaitAsync(Timeout);
                Assert.Equal(2, WorkerContexts.Count);
                Assert.NotSame(WorkerContexts.ToArray()[0], WorkerContexts.ToArray()[1]);
            }
            finally
            {
                await StopAsync();
            }
        }

        internal void ReleaseDatabase() => _releaseDatabase.TrySetResult();

        internal async Task StopAsync()
        {
            if (_stopped) return;
            ReleaseDatabase();
            await _workerCancellation.CancelAsync();
            using var stopDeadline = new CancellationTokenSource(Timeout);
            try
            {
                await Worker.StopAsync(stopDeadline.Token);
                if (Worker.ExecuteTask is { } executeTask)
                {
                    try { await executeTask.WaitAsync(stopDeadline.Token); }
                    catch (OperationCanceledException) when (_workerCancellation.IsCancellationRequested && executeTask.IsCanceled) { }
                    Assert.True(executeTask.IsCompleted);
                }
            }
            finally
            {
                ExecuteCompletedBeforeDisposal = Worker.ExecuteTask?.IsCompleted == true;
                _stopped = Worker.ExecuteTask == null || ExecuteCompletedBeforeDisposal;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            try
            {
                await StopAsync();
            }
            finally
            {
                // Preserve unexpected startup/observation/stop errors. Never dispose
                // scoped resources beneath a still-running ExecuteTask.
                if (Worker.ExecuteTask == null || Worker.ExecuteTask.IsCompleted)
                {
                    Worker.Dispose();
                    await _provider.DisposeAsync();
                    ProviderDisposedAfterExecuteCompleted = true;
                    _workerCancellation.Dispose();
                    _disposed = true;
                }
            }
        }
    }

    private sealed class WorkerContext : StudentDbContext
    {
        private bool _holdNextSave;
        private readonly TaskCompletionSource _entered;
        private readonly TaskCompletionSource _release;
        private readonly Action _onDisposed;
        internal bool Disposed { get; private set; }

        internal WorkerContext(DbContextOptions<StudentDbContext> options, bool holdNextSave,
            TaskCompletionSource entered, TaskCompletionSource release, Action onDisposed) : base(options)
        {
            _holdNextSave = holdNextSave;
            _entered = entered;
            _release = release;
            _onDisposed = onDisposed;
        }

        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            if (_holdNextSave)
            {
                _holdNextSave = false;
                using (this.GetService<IConcurrencyDetector>().EnterCriticalSection())
                {
                    _entered.TrySetResult();
                    await _release.Task.WaitAsync(WorkerFixture.Timeout, cancellationToken);
                }
            }
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        public override void Dispose()
        {
            base.Dispose();
            Disposed = true;
            _onDisposed();
        }
    }
}
