using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Host.Agents;

// Keep a bounded, verified copy for consecutive 48 KiB reads. The grant and hold are
// checked on every request, including a cache hit. Offset zero always rechecks storage.
internal sealed class TutoringImageChunks : IDisposable
{
    internal const int ChunkBytes = 48 * 1024;
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 });

    internal async Task<byte[]> ReadAsync(OriginalDescriptor image, SharedOriginalStore originals, int offset, CancellationToken ct)
    {
        if (offset != 0 && cache.TryGetValue(image, out byte[]? hit) && hit != null) return hit;
        var bytes = await originals.VerifiedBytesAsync(image, ct);
        if (bytes.Length > ChunkBytes)
            cache.Set(image, bytes, new MemoryCacheEntryOptions().SetSize(bytes.Length).SetAbsoluteExpiration(TimeSpan.FromMinutes(1)));
        return bytes;
    }

    public void Dispose() => cache.Dispose();
}

internal sealed class TutoringTools(TutoringStore store, StudentDbContext db, IServiceProvider services,
    SharedOriginalStore originals, TutoringImageChunks chunks)
{
    private static McpException Denied() => new("无法访问该答疑记录或图片。");

    private void Require(Guid student, string tool, int page = 1)
    {
        var key = AgentAccess.Current(services);
        if (!key.Students.Contains(student) || !AgentAccess.Allows(key, tool) || page is < 1 or > 100000)
            throw Denied();
    }

    [McpServerTool(Name = "list_tutoring_conversations", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("列出学生答疑会话。needsAttention=true 仅选含已完成拍照提问的会话。revision 为已完成轮数。")]
    public async Task<object> List(Guid studentId, CancellationToken ct, bool? needsAttention = null, int page = 1)
    {
        Require(studentId, "list_tutoring_conversations", page);
        await store.ExpireAsync(studentId, ct);
        var rows = await store.ListAsync(studentId, null, needsAttention, (page - 1) * 20, 21, ct);
        return new { items = rows.Take(20), hasMore = rows.Count > 20 };
    }

    [McpServerTool(Name = "get_tutoring_conversation", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("按时间顺序逐页读取答疑问题、回答、重试和状态。仅 completed 是完整回答。answerMode=review 是对 reviewOf 那轮回答的复核，不是新问题，也没有 inputs。图片按 executionId 和 index 单独读取。")]
    public async Task<object> Detail(Guid studentId, Guid conversationId, CancellationToken ct, int page = 1)
    {
        Require(studentId, "get_tutoring_conversation", page);
        await store.ExpireAsync(studentId, ct);
        await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var summary = (await store.ListAsync(studentId, conversationId, null, 0, 1, ct)).SingleOrDefault() ?? throw Denied();
        var rows = await store.AttemptsAsync(studentId, conversationId, null, false, ct, page - 1, 1, includePhotos: false);
        var row = rows.SingleOrDefault() ?? throw Denied();
        var latest = await store.LatestAsync(studentId, conversationId, ct);
        return new
        {
            summary, executionId = row.Id, row.RetryOf, row.AnswerMode, row.ReviewOf, row.Agent, row.Status, row.Answer, row.ErrorCode,
            row.CreatedAt, row.UpdatedAt, hasMore = latest != row.Id,
            inputs = row.Questions().Select((q, index) => new { index, q.Content, hasImage = q.Image != null })
        };
    }

    [McpServerTool(Name = "get_tutoring_image", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("读取答疑原图。index 是本轮输入序号，从 0 开始。offset 以字节计，content 为 Base64。")]
    public async Task<object> Image(Guid studentId, Guid executionId, int index, CancellationToken ct, int offset = 0)
    {
        Require(studentId, "get_tutoring_image");
        if (offset is < 0 or >= 10 * 1024 * 1024) throw Denied();
        var image = await store.PhotoAsync(studentId, executionId, index, ct) ?? throw Denied();
        if (offset >= image.ByteLength) throw Denied();
        byte[] bytes;
        try { bytes = await chunks.ReadAsync(image, originals, offset, ct); }
        catch (Exception e) when (e is IOException or Minio.Exceptions.MinioException or HttpRequestException or ArgumentException)
        { throw Denied(); }
        var end = Math.Min(offset + TutoringImageChunks.ChunkBytes, bytes.Length);
        return new { mediaType = image.MimeType, offset, totalBytes = bytes.Length, content = bytes[offset..end],
            nextOffset = end < bytes.Length ? end : (int?)null };
    }
}
