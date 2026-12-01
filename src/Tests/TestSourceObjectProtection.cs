using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Domain.Tests;

internal sealed class TestSourceObjectProtection : ISourceObjectProtection
{
    public Task<bool> DeleteIfUnreferencedAsync(string key, IOssService oss, CancellationToken cancellationToken = default) => oss.DeleteAsync(key);
}
