using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ruoyu.Study.Student.Database.Entities;

/// <summary>
/// 一次录音收听（ADR-0022）。id 由浏览器在开始播放时生成；visit_id 串起同一次进入听课文。
/// Doctheca 的 ID 与创建时由服务端从 Doctheca 取得的名称快照并存；listened_ms 只增不减，
/// 且不超过 started_at 起的真实时长（另加 5 秒容差）。有效性由视图 textbook_listening_effective_session 计算。
/// </summary>
[Table("textbook_listening_session")]
public class TextbookListeningSessionEntity
{
    [Column("id")]
    public Guid Id { get; set; }

    [Column("visit_id")]
    public Guid VisitId { get; set; }

    [Column("student_id")]
    public Guid StudentId { get; set; }

    [Column("document_id")]
    public Guid DocumentId { get; set; }

    /// <summary>学生选择的课文节点（Unit 或 Section）。</summary>
    [Column("scope_node_id")]
    public Guid ScopeNodeId { get; set; }

    /// <summary>录音直接挂接的节点；等于 scope_node_id 或其子孙。</summary>
    [Column("node_id")]
    public Guid NodeId { get; set; }

    [Column("audio_id")]
    public Guid AudioId { get; set; }

    [Column("document_title")]
    [Required]
    public string DocumentTitle { get; set; } = string.Empty;

    [Column("scope_path")]
    [Required]
    public string ScopePath { get; set; } = string.Empty;

    [Column("node_path")]
    [Required]
    public string NodePath { get; set; } = string.Empty;

    /// <summary>录音所在节点的层级名，例如 Unit 或 Section。</summary>
    [Column("level_name")]
    [Required]
    public string LevelName { get; set; } = string.Empty;

    [Column("file_name")]
    [Required]
    public string FileName { get; set; } = string.Empty;

    /// <summary>实际播放的真实时长（毫秒，按播放进度推进计算，倍速按实际花费时间）。</summary>
    [Column("listened_ms")]
    public long ListenedMs { get; set; }

    [Column("max_position_ms")]
    public long MaxPositionMs { get; set; }

    [Column("duration_ms")]
    public long? DurationMs { get; set; }

    [Column("completed")]
    public bool Completed { get; set; }

    [Column("started_at")]
    public DateTimeOffset StartedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public StudentProfileEntity Student { get; set; } = null!;
}
