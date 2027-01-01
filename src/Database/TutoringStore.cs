using System.ComponentModel.DataAnnotations.Schema;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Common.Oss;

namespace Ruoyu.Study.Student.Database;

public sealed record TutorMessage(string Role, string Content,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Image = null);

public sealed record TutorSummary(Guid Id, string Title, DateTime CreatedAt, DateTime UpdatedAt,
    int Revision, bool NeedsAttention, bool TitlePending);

public sealed record TutorAttempt(Guid Id, Guid ConversationId, Guid? RetryOf, string Agent, string Inputs,
    string Status, string Answer, string? ErrorCode, DateTime CreatedAt, DateTime UpdatedAt,
    Guid? ReviewOf)
{
    [NotMapped] public Dictionary<int, string> Photos { get; } = [];

    public TutorMessage[] Questions()
    {
        var messages = JsonSerializer.Deserialize<TutorMessage[]>(Inputs, JsonSerializerOptions.Web)!;
        foreach (var (index, image) in Photos) messages[index] = messages[index] with { Image = image };
        return messages;
    }
}

internal sealed record TutorPhoto(Guid ExecutionId, int Index, Guid ImageId);
internal sealed record ConversationPhoto(Guid ConversationId, Guid ImageId);

public sealed record TutorProgress(Guid ConversationId, string Status, string Answer, string? ErrorCode);

/// <summary>ReviewOf names the earlier answer that this attempt checks. It is absent for a question.</summary>
public sealed record TutorAdmission(Guid Id, Guid ConversationId, List<TutorMessage> Messages,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ReviewOf = null);

public sealed class TutoringConflict(string code) : Exception(code);

internal sealed partial class TutoringStore(StudentDbContext db, SharedOriginalStore originals)
{
    internal const string Schema = """
        CREATE TABLE IF NOT EXISTS tutoring_execution (
            student_id uuid NOT NULL REFERENCES student_profile(id) ON DELETE CASCADE,
            id uuid NOT NULL, conversation_id uuid NOT NULL, retry_of uuid,
            position bigint GENERATED ALWAYS AS IDENTITY,
            agent text NOT NULL, title text NOT NULL, inputs text NOT NULL, has_image boolean NOT NULL,
            status text NOT NULL CHECK(status IN ('running','completed','cancelled','failed','interrupted')),
            answer text NOT NULL DEFAULT '', error_code text,
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            PRIMARY KEY(student_id,id)
        );
        CREATE INDEX IF NOT EXISTS ix_tutoring_history ON tutoring_execution(student_id,conversation_id,position);
        CREATE UNIQUE INDEX IF NOT EXISTS ix_tutoring_active ON tutoring_execution(student_id) WHERE status='running';
        CREATE TABLE IF NOT EXISTS tutoring_image (
            student_id uuid NOT NULL, execution_id uuid NOT NULL, ordinal integer NOT NULL,
            image_id uuid NOT NULL REFERENCES shared_original(image_id),
            CHECK (ordinal BETWEEN 0 AND 8),
            PRIMARY KEY(student_id,execution_id,ordinal),
            FOREIGN KEY(student_id,execution_id) REFERENCES tutoring_execution(student_id,id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS ix_tutoring_original ON tutoring_image(image_id);
        """;

    // The database deadline also covers loss of the generating process.
    public Task ExpireAsync(Guid student, CancellationToken ct) => db.Database.ExecuteSqlAsync($"""
        UPDATE tutoring_execution SET status='interrupted',error_code='EXECUTION_TIMEOUT',updated_at=clock_timestamp()
        WHERE student_id={student} AND status='running' AND created_at <= clock_timestamp()-interval '5 minutes'
        """, ct);

    public Task<List<TutorSummary>> ListAsync(Guid student, Guid? conversation, bool? photos, int offset, int limit, CancellationToken ct)
        => db.Database.SqlQuery<TutorSummary>($"""
            SELECT c.id AS "Id", c.title AS "Title", min(created_at) AS "CreatedAt",
                COALESCE(c.title_pending_until > now(), false) AS "TitlePending",
                max(updated_at) AS "UpdatedAt", count(*) FILTER (WHERE status='completed')::int AS "Revision",
                bool_or(status='completed' AND has_image) AS "NeedsAttention"
            FROM tutoring_execution e JOIN tutoring_conversation c
                ON c.student_id=e.student_id AND c.id=e.conversation_id
            WHERE c.deleted_at IS NULL AND e.student_id={student} AND ({conversation}::uuid IS NULL OR c.id={conversation})
            GROUP BY c.student_id,c.id
            HAVING ({photos}::boolean IS NULL OR bool_or(status='completed' AND has_image)={photos})
            ORDER BY max(updated_at) DESC, c.id LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct);

    public async Task<List<TutorAttempt>> AttemptsAsync(Guid student, Guid? conversation, Guid? execution, bool completed,
        CancellationToken ct, int offset = 0, int limit = int.MaxValue, bool includePhotos = true)
    {
        var rows = await db.Database.SqlQuery<TutorAttempt>($"""
            SELECT id AS "Id", conversation_id AS "ConversationId", retry_of AS "RetryOf", agent AS "Agent",
                inputs AS "Inputs", status AS "Status", answer AS "Answer", error_code AS "ErrorCode",
                created_at AS "CreatedAt", updated_at AS "UpdatedAt",
                review_of AS "ReviewOf"
            FROM tutoring_visible_execution WHERE student_id={student}
                AND ({conversation}::uuid IS NULL OR conversation_id={conversation})
                AND ({execution}::uuid IS NULL OR id={execution})
                AND (NOT {completed} OR status='completed')
            ORDER BY position LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct);
        if (!includePhotos || rows.Count == 0) return rows;
        var attempts = rows.ToDictionary(row => row.Id);
        var ids = attempts.Keys.ToArray();
        var photos = await db.Database.SqlQuery<TutorPhoto>($"""
            SELECT execution_id AS "ExecutionId",ordinal AS "Index",image_id AS "ImageId" FROM tutoring_image
            WHERE student_id={student} AND execution_id=ANY({ids})
            """).ToListAsync(ct);
        var loaded = new Dictionary<(Guid Conversation, Guid Image), string>();
        foreach (var photo in photos)
        {
            var attempt = attempts[photo.ExecutionId];
            var key = (attempt.ConversationId, photo.ImageId);
            if (!loaded.TryGetValue(key, out var data))
            {
                var image = await originals.HeldAsync(student.ToString("D"), "chat", attempt.ConversationId, photo.ImageId, ct)
                    ?? throw new IOException("Missing conversation hold.");
                var bytes = await originals.VerifiedBytesAsync(image, ct);
                data = $"data:{image.MimeType};base64,{Convert.ToBase64String(bytes)}";
                loaded.Add(key, data);
            }
            attempt.Photos.Add(photo.Index, data);
        }
        foreach (var row in rows)
        {
            var inputs = JsonSerializer.Deserialize<TutorMessage[]>(row.Inputs, JsonSerializerOptions.Web)!;
            if (row.Photos.Count != inputs.Count(q => q.Image != null)
                || row.Photos.Any(p => p.Key >= inputs.Length || inputs[p.Key].Image == null))
                throw new IOException("Inconsistent tutoring image reference.");
        }
        return rows;
    }

    internal async Task<OriginalDescriptor?> PhotoAsync(Guid student, Guid execution, int index, CancellationToken ct)
    {
        var reference = await db.Database.SqlQuery<ConversationPhoto>($"""
            SELECT e.conversation_id AS "ConversationId",i.image_id AS "ImageId"
            FROM tutoring_image i JOIN tutoring_visible_execution e ON e.student_id=i.student_id AND e.id=i.execution_id
            WHERE i.student_id={student} AND i.execution_id={execution} AND i.ordinal={index}
            """).SingleOrDefaultAsync(ct);
        return reference == null ? null :
            await originals.HeldAsync(student.ToString("D"), "chat", reference.ConversationId, reference.ImageId, ct);
    }

    public Task<TutorProgress?> ProgressAsync(Guid student, Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<TutorProgress>($"""
            SELECT conversation_id AS "ConversationId",status AS "Status",answer AS "Answer",error_code AS "ErrorCode"
            FROM tutoring_visible_execution WHERE student_id={student} AND id={id}
            """).SingleOrDefaultAsync(ct);

    public Task<Guid> LatestAsync(Guid student, Guid conversation, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM tutoring_visible_execution WHERE student_id={student} AND conversation_id={conversation}
            ORDER BY position DESC LIMIT 1
            """).SingleOrDefaultAsync(ct);

    public static List<TutorMessage> History(IEnumerable<TutorAttempt> attempts)
    {
        var messages = new List<TutorMessage>();
        foreach (var attempt in attempts.Where(a => a.Status == "completed"))
        {
            messages.AddRange(attempt.Questions());
            messages.Add(new("assistant", attempt.Answer));
        }
        return messages;
    }

    public async Task<TutorAdmission> AdmitAsync(Guid student, Guid id, Guid? conversation, Guid? retry,
        TutorMessage[] questions, string agent, CancellationToken ct, Guid? reviewOf = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockStudentAsync(student, ct)) throw new TutoringConflict("CONVERSATION_NOT_FOUND");
        await ExpireAsync(student, ct);
        // Hidden attempts still reserve their primary keys. Never turn a duplicate into a failed INSERT.
        var duplicate = await db.Database.SqlQuery<bool>($"""
            SELECT c.deleted_at IS NOT NULL AS "Value" FROM tutoring_execution e
            JOIN tutoring_conversation c ON c.student_id=e.student_id AND c.id=e.conversation_id
            WHERE e.student_id={student} AND e.id={id}
            """).ToListAsync(ct);
        if (duplicate.Count > 0) throw new TutoringConflict(duplicate[0] ? "EXECUTION_NOT_FOUND" : "EXECUTION_ID_IN_USE");
        if (conversation.HasValue && await LatestAsync(student, conversation.Value, ct) == Guid.Empty)
            throw new TutoringConflict("CONVERSATION_NOT_FOUND");
        if (retry.HasValue && await ProgressAsync(student, retry.Value, ct) == null)
            throw new TutoringConflict("EXECUTION_NOT_FOUND");
        if (reviewOf.HasValue)
        {
            var target = await ProgressAsync(student, reviewOf.Value, ct);
            if (target?.ConversationId != conversation) throw new TutoringConflict("EXECUTION_NOT_FOUND");
            if (target!.Status != "completed") throw new TutoringConflict("EXECUTION_STATE_CHANGED");
        }
        if (await db.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM tutoring_execution WHERE student_id={student} AND status='running'").AnyAsync(ct))
            throw new TutoringConflict("CONVERSATION_BUSY");
        if (retry is Guid prior)
        {
            var source = (await AttemptsAsync(student, null, prior, false, ct)).SingleOrDefault()
                ?? throw new TutoringConflict("EXECUTION_NOT_FOUND");
            if (source.Status == "completed" || await LatestAsync(student, source.ConversationId, ct) != prior)
                throw new TutoringConflict("EXECUTION_STATE_CHANGED");
            conversation = source.ConversationId;
            questions = source.Questions();
            reviewOf = source.ReviewOf;
        }
        var owner = conversation ?? Guid.NewGuid();
        var messages = new List<TutorMessage>();
        if (conversation.HasValue)
        {
            messages = History(await AttemptsAsync(student, owner, null, true, ct));
        }
        else
        {
            var caption = string.Join(" ", questions.Select(q => q.Content.Trim()).Where(text => text.Length > 0));
            var title = caption.Length == 0 ? "图片提问" : string.Concat(caption.EnumerateRunes().Take(48));
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO tutoring_conversation(student_id,id,title) VALUES ({student},{owner},{title})
                """, ct);
        }
        messages.AddRange(questions);
        if (messages.Count >= 80 || messages.Sum(m => (long)(m.Image?.Length ?? 0)) > 128 * 1024 * 1024)
            throw new TutoringConflict("PAYLOAD_TOO_LARGE");
        var inputs = JsonSerializer.Serialize(questions.Select(q => q.Image == null ? q :
            q with { Image = q.Image[5..q.Image.IndexOf(';')] }), JsonSerializerOptions.Web);
        var photo = questions.Any(q => q.Image != null);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO tutoring_execution(student_id,id,conversation_id,retry_of,agent,inputs,has_image,status,review_of)
            VALUES ({student},{id},{owner},{retry},{agent},{inputs},{photo},'running',{reviewOf})
            """, ct);
        if (retry is Guid sourceId)
        {
            // The original attempt and its conversation hold were checked when rebuilding the input.
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO tutoring_image(student_id,execution_id,ordinal,image_id)
                SELECT student_id,{id},ordinal,image_id FROM tutoring_image
                WHERE student_id={student} AND execution_id={sourceId}
                """, ct);
        }
        else if (photo)
        {
            await AttachPhotosAsync(student, owner, id, questions, ct);
        }
        await tx.CommitAsync(ct);
        if (messages.Any(m => m.Image != null))
        {
            // Release the admission transaction first. The worker must see every new hold.
            try
            {
                await WaitForPagesAsync(student,owner,id,ct);
                var current = (await AttemptsAsync(student,owner,id,false,ct)).SingleOrDefault();
                if (current?.Status != "running") throw new TutoringConflict("EXECUTION_STATE_CHANGED");
                messages = History(await AttemptsAsync(student,owner,null,true,ct));
                messages.AddRange(current.Questions());
                if (messages.Sum(m => (long)(m.Image?.Length ?? 0)) > 128 * 1024 * 1024)
                    throw new TutoringConflict("PAYLOAD_TOO_LARGE");
            }
            catch (Exception error)
            {
                await SaveAsync(student,id,"","failed",error is TutoringConflict conflict
                    ? conflict.Message : "IMAGE_UNAVAILABLE",CancellationToken.None);
                throw;
            }
        }
        return new(id, owner, messages, reviewOf);
    }

    internal async Task WaitForPagesAsync(Guid student, Guid conversation, Guid execution, CancellationToken ct)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var pending = await db.Database.SqlQuery<string>($"""
                SELECT coalesce(i.orientation_status,'complete') AS "Value"
                FROM tutoring_visible_execution e JOIN tutoring_image t
                    ON e.student_id=t.student_id AND e.id=t.execution_id
                JOIN image i ON i.image_id=t.image_id
                WHERE e.student_id={student} AND e.conversation_id={conversation}
                    AND (e.id={execution} OR e.status='completed')
                    AND i.orientation_status IS NOT NULL AND i.orientation_status<>'complete'
                """).ToListAsync(ct);
            if (pending.Count == 0) return;
            if (pending.Contains("failed")) throw new TutoringConflict("INVALID_REQUEST");
            if (started.Elapsed >= TimeSpan.FromMinutes(2)) throw new TutoringConflict("IMAGE_PENDING");
            if ((await ProgressAsync(student,execution,ct))?.Status != "running")
                throw new TutoringConflict("EXECUTION_STATE_CHANGED");
            await Task.Delay(300,ct);
        }
    }

    private async Task AttachPhotosAsync(Guid student, Guid owner, Guid id, TutorMessage[] questions, CancellationToken ct)
    {
        var attached = new Dictionary<string, Guid>(StringComparer.Ordinal);
        for (var i = 0; i < questions.Length; i++)
        {
            if (questions[i].Image is not string image) continue;
            if (!attached.TryGetValue(image, out var imageId))
            {
                var bytes = Convert.FromBase64String(image[(image.IndexOf(',') + 1)..]);
                if (SharedOriginalStore.DetectMime(bytes) != image[5..image.IndexOf(';')])
                    throw new TutoringConflict("INVALID_REQUEST");
                try { if (!originals.Orient) { using var decoded = GuardedImageDecoder.LoadQuestion(bytes); } }
                catch (Exception e) when (e is ArgumentException or ImageMagick.MagickException)
                { throw new TutoringConflict("INVALID_REQUEST"); }
                try
                {
                    var original = await originals.HoldInTransactionAsync(student.ToString("D"), "chat", owner, bytes, ct);
                    imageId = original.ImageId;
                }
                catch (OriginalConflict) { throw new TutoringConflict("DUPLICATE_UPLOAD"); }
                attached.Add(image, imageId);
            }
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO tutoring_image(student_id,execution_id,ordinal,image_id)
                VALUES ({student},{id},{i},{imageId})
                """, ct);
        }
    }

    public Task<int> StopAsync(Guid student, Guid id, CancellationToken ct) => db.Database.ExecuteSqlAsync($"""
        UPDATE tutoring_execution SET status='cancelled',updated_at=clock_timestamp()
        WHERE student_id={student} AND id={id} AND status='running'
        """, ct);

    // A stop or timeout that won the race permanently fences late output.
    public enum SaveResult { Rejected, Saved, TitleRequested }

    public async Task<SaveResult> SaveAsync(Guid student, Guid id, string answer, string status, string? error, CancellationToken ct)
    {
        await using var tx = status == "completed" ? await db.Database.BeginTransactionAsync(ct) : null;
        var saved = await db.Database.ExecuteSqlAsync($"""
            UPDATE tutoring_execution SET answer={answer},status={status},error_code={error},updated_at=clock_timestamp()
            WHERE student_id={student} AND id={id} AND status='running'
                AND starts_with({answer},answer)
                AND created_at > clock_timestamp()-interval '5 minutes'
            """, ct);
        if (saved == 0) return SaveResult.Rejected;
        if (tx == null) return SaveResult.Saved;

        // Only the first committed answer may name this conversation, including a successful retry.
        var requested = await db.Database.ExecuteSqlAsync($"""
            UPDATE tutoring_conversation c
            SET title_execution_id={id}, title_pending_until=clock_timestamp()+interval '3 minutes'
            FROM tutoring_execution e
            WHERE c.student_id={student} AND e.student_id=c.student_id AND e.conversation_id=c.id AND e.id={id}
                AND c.deleted_at IS NULL AND c.title_execution_id IS NULL AND NOT EXISTS (
                    SELECT FROM tutoring_execution prior WHERE prior.student_id=c.student_id
                        AND prior.conversation_id=c.id AND prior.status='completed' AND prior.id<>{id})
            """, ct);
        await tx.CommitAsync(ct);
        return requested == 1 ? SaveResult.TitleRequested : SaveResult.Saved;
    }

    public Task<int> FinishTitleAsync(Guid student, Guid conversation, Guid execution, string? title, CancellationToken ct)
        => db.Database.ExecuteSqlAsync($"""
            UPDATE tutoring_conversation SET title=COALESCE({title},title), title_pending_until=NULL
            WHERE student_id={student} AND id={conversation} AND deleted_at IS NULL AND title_execution_id={execution}
                AND title_pending_until > clock_timestamp()
            """, ct);
}
