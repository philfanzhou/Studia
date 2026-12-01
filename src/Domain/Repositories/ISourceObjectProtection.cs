using Ruoyu.Study.Common.Oss;

namespace Ruoyu.Study.Student.Domain.Repositories;

public interface ISourceObjectProtection
{
    Task<bool> DeleteIfUnreferencedAsync(string key, IOssService oss, CancellationToken cancellationToken = default);
}
