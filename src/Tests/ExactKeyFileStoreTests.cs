using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class ExactKeyFileStoreTests
{
    [Fact]
    public async Task ExactKeysKeepIndependentFullBytesAcrossCopyDeleteAndRewriteAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "student-exact-keys-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = new ExactKeyFileStore(root);
            var keys = new[] { "uploads/CURRENT.jpg", "uploads/current.jpg", "uploads/Legacy/a.jpg",
                "uploads/legacy/a.jpg", "uploads/猫😀.jpg", "uploads/café.jpg", "uploads/cafe\u0301.jpg" };
            var expected = keys.Select((key, index) => (key, bytes: Enumerable.Range(0, 8193 + index)
                .Select(value => (byte)(value + index)).ToArray()))
                .ToDictionary(item => item.key, item => item.bytes, StringComparer.Ordinal);
            await Task.WhenAll(expected.Select(item => files.WriteAsync(item.Key, item.Value)));
            Assert.Equal(keys.Length, keys.Select(files.GetFilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            foreach (var key in keys)
            {
                Assert.Equal(root, Path.GetDirectoryName(files.GetFilePath(key)));
                Assert.Equal(32, Path.GetFileName(files.GetFilePath(key)).Length);
                var concurrentPaths = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => files.GetFilePath(key))));
                Assert.All(concurrentPaths, path => Assert.Equal(files.GetFilePath(key), path));
                await AssertBytesAsync(files, key, expected[key]);
            }
            var copiedKey = "mistakes/猫😀/original";
            await files.CopyObjectAsync(keys[0], copiedKey);
            await AssertBytesAsync(files, copiedKey, expected[keys[0]]);
            var originalPath = files.GetFilePath(keys[0]);
            Assert.True(await files.DeleteAsync(keys[0]));
            Assert.False(await files.ObjectExistsAsync(keys[0]));
            await Assert.ThrowsAsync<FileNotFoundException>(() => files.DownloadAsync(keys[0]));
            Assert.False(await files.DeleteAsync(keys[0]));
            foreach (var key in keys.Skip(1)) await AssertBytesAsync(files, key, expected[key]);
            await AssertBytesAsync(files, copiedKey, expected[keys[0]]);
            await files.WriteAsync(keys[0], expected[keys[0]]);
            Assert.Equal(originalPath, files.GetFilePath(keys[0]));
            await AssertBytesAsync(files, keys[0], expected[keys[0]]);
            // Every exact key can be removed without deleting any other remaining original.
            for (var index = 0; index < keys.Length; index++)
            {
                Assert.True(await files.DeleteAsync(keys[index]));
                foreach (var key in keys.Skip(index + 1)) await AssertBytesAsync(files, key, expected[key]);
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static async Task AssertBytesAsync(ExactKeyFileStore files, string key, byte[] expected)
    {
        Assert.True(await files.ObjectExistsAsync(key));
        await using var source = await files.DownloadAsync(key);
        Assert.IsType<FileStream>(source);
        using var copy = new MemoryStream();
        await source.CopyToAsync(copy);
        Assert.Equal(expected, copy.ToArray());
    }
}
