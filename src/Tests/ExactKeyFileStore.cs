using System.Collections.Concurrent;

namespace Ruoyu.Study.Student.Domain.Tests;

// The host filesystem must never interpret an object key's casing, Unicode or path segments.
internal sealed class ExactKeyFileStore
{
    private readonly string _root;
    private readonly ConcurrentDictionary<string, string> _paths = new(StringComparer.Ordinal);

    internal ExactKeyFileStore(string root)
    {
        _root = Path.GetFullPath(root);
        Directory.CreateDirectory(_root);
    }

    internal string GetFilePath(string key) =>
        _paths.GetOrAdd(key, _ => Path.Combine(_root, Guid.NewGuid().ToString("N")));

    internal Task WriteAsync(string key, byte[] bytes) => File.WriteAllBytesAsync(GetFilePath(key), bytes);

    internal Task<Stream> DownloadAsync(string key) => Task.FromResult<Stream>(new FileStream(
        GetFilePath(key), FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous));

    internal async Task CopyObjectAsync(string sourceKey, string targetKey)
    {
        await using var source = await DownloadAsync(sourceKey);
        await using var target = new FileStream(GetFilePath(targetKey), FileMode.Create, FileAccess.Write,
            FileShare.None, 4096, FileOptions.Asynchronous);
        await source.CopyToAsync(target);
    }

    internal Task<string> GetPresignedUrlAsync(string key, int expirySeconds = 3600) => Task.FromResult(GetFilePath(key));

    internal Task<bool> ObjectExistsAsync(string key) => Task.FromResult(File.Exists(GetFilePath(key)));

    internal Task<bool> DeleteAsync(string key)
    {
        var file = GetFilePath(key);
        if (!File.Exists(file)) return Task.FromResult(false);
        File.Delete(file);
        return Task.FromResult(true);
    }
}
