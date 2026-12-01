using System.Threading.Channels;
using System.Threading.Tasks;

namespace Ruoyu.Study.Student.Domain.Services;

public interface IUploadAnalysisQueue
{
    bool Enqueue(Guid recordId);
    ValueTask<Guid> DequeueAsync(System.Threading.CancellationToken cancellationToken);
}

public class UploadAnalysisQueue : IUploadAnalysisQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false
    });

    public bool Enqueue(Guid recordId) => _channel.Writer.TryWrite(recordId);

    public async ValueTask<Guid> DequeueAsync(System.Threading.CancellationToken cancellationToken) =>
        await _channel.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
}
