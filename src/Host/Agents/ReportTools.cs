using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Service;

namespace Ruoyu.Study.Student.Host.Agents;

internal sealed class ReportTools(StudentDbContext db, IServiceProvider services)
{
    private readonly AnalysisArchiveStore store = new(db);

    private AgentKey Require(Guid studentId, int subject, string permission)
    {
        var key = AgentAccess.Current(services);
        if (!key.Has(permission) || !key.Students.Contains(studentId) || !key.Subjects.Contains(subject))
            throw new McpException("无法访问此档案。");
        return key;
    }

    [McpServerTool(Name = "list_analysis_reports", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("按学生及学科编号查询报告摘要，term 精确匹配学期，每页 20 条，最新在前。")]
    public async Task<object> List(Guid studentId, int subject, CancellationToken ct, string? term = null, int page = 1)
    {
        Require(studentId, subject, "reports:read");
        if (page is < 1 or > 100000 || term?.Length > 64) throw new McpException("学期或页码无效。");
        var reports = await store.ListAsync(studentId, subject, string.IsNullOrWhiteSpace(term) ? null : term, page, ct);
        return new { items = reports.Take(20), hasMore = reports.Count > 20 };
    }

    private async Task<ReportContent> Read(Guid studentId, int subject, Guid reportId, int? revision, CancellationToken ct)
    {
        Require(studentId, subject, "reports:read");
        return await store.ReadAsync(studentId, subject, reportId, revision, ct) ?? throw new McpException("无法访问此版本。");
    }

    [McpServerTool(Name = "get_analysis_report", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("读取学习报告及获授权的附件目录，省略 revision 时读取最新版本。")]
    public async Task<object> Get(Guid studentId, int subject, Guid reportId, CancellationToken ct, int? revision = null)
    {
        var report = await Read(studentId, subject, reportId, revision, ct);
        var key = AgentAccess.Current(services);
        var full = key.Has("reports:private");
        var files = key.Has("reports:materials")
            ? await store.FilesAsync(reportId, report.Revision, full ? "private" : "student", ct) : [];
        var body = JsonSerializer.Deserialize<JsonElement>(report.Body);
        return new
        {
            studentId, report.Id, subject, report.Term, report.AnalysisDate, report.Revision,
            report.PreviousReport, report.PreviousRevision, files,
            body = full ? body : ArchiveRequest.PublicBody(body)
        };
    }

    [McpServerTool(Name = "list_report_revisions", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("列出指定报告的修订版本、时间和原因。")]
    public async Task<object> History(Guid studentId, int subject, Guid reportId, CancellationToken ct)
    {
        await Read(studentId, subject, reportId, null, ct);
        return new { items = await store.HistoryAsync(reportId, ct) };
    }

    [McpServerTool(Name = "get_report_material", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("按报告版本和附件 ID 读取授权文件。offset 为字节偏移，每次最多 48 KiB，content 为 Base64。")]
    public async Task<object> Material(Guid studentId, int subject, Guid reportId, int revision, Guid fileId,
        CancellationToken ct, int offset = 0)
    {
        var key = Require(studentId, subject, "reports:materials");
        await Read(studentId, subject, reportId, revision, ct);
        var files = await store.FilesAsync(reportId, revision, key.Has("reports:private") ? "private" : "student", ct);
        var file = files.SingleOrDefault(f => f.Id == fileId);
        if (file == null || await store.DownloadAsync(reportId, revision, fileId, ct) is not { } bytes)
            throw new McpException("附件不可用。");
        if (offset < 0 || offset >= bytes.Length) throw new McpException("偏移无效。");
        int count = Math.Min(bytes.Length - offset, 48 * 1024);
        return new { file.Name, file.Sha256, offset, totalBytes = bytes.Length,
            content = Convert.ToBase64String(bytes, offset, count),
            nextOffset = offset + count < bytes.Length ? offset + count : (int?)null };
    }

    [McpServerTool(Name = "create_analysis_report", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("创建正式学习分析报告。expectedRevision=0，重试使用原 requestId 和完整原文。body 必含 title、summary、scope 和 findings，每项含 title、assessment。无附件传 files=[]。附件 content 为 Base64，sha256 为小写十六进制。")]
    public Task<RevisionReceipt> Create(Guid studentId, ArchiveRequest report, CancellationToken ct) =>
        Save(studentId, null, report, ct);

    [McpServerTool(Name = "revise_analysis_report", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("追加完整修订快照。expectedRevision 是当前版本，reason 说明修订原因。保留原学期、学科、分析日期和前序引用，重试使用相同 requestId。")]
    public Task<RevisionReceipt> Revise(Guid studentId, Guid reportId, ArchiveRequest report, CancellationToken ct) =>
        Save(studentId, reportId, report, ct);

    private async Task<RevisionReceipt> Save(Guid studentId, Guid? id, ArchiveRequest report, CancellationToken ct)
    {
        if (report == null || !report.Valid(id.HasValue)) throw new McpException("报告或附件格式无效。");
        var key = Require(studentId, report.Subject, "reports:write");
        return await AnalysisArchiveEndpoints.SaveAsync(db, studentId, id, key.Name, report, ct)
            ?? throw new McpException("保存冲突，请核对版本、前序报告和请求 ID。");
    }
}
