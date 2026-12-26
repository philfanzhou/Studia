using Microsoft.EntityFrameworkCore;

namespace Ruoyu.Study.Student.Database;

internal sealed record AdminConversation(Guid Id, string Title, DateTime UpdatedAt, DateTime? DeletedAt,
    Guid? DeletedBy, string? DeleteReason);

internal sealed partial class TutoringStore
{
    // Admission and visibility changes must agree on the same lock, even across replicas.
    private async Task<bool> LockStudentAsync(Guid student, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM student_profile WHERE id={student} FOR UPDATE
            """).ToListAsync(ct);
        return rows.Count == 1;
    }

    internal Task<List<AdminConversation>> ListForAdminAsync(Guid student, bool deleted, int page, CancellationToken ct)
        => db.Database.SqlQuery<AdminConversation>($"""
            SELECT c.id AS "Id", c.title AS "Title", max(e.updated_at) AS "UpdatedAt",
                c.deleted_at AS "DeletedAt", c.deleted_by AS "DeletedBy", c.delete_reason AS "DeleteReason"
            FROM tutoring_conversation c JOIN tutoring_execution e
                ON e.student_id=c.student_id AND e.conversation_id=c.id
            WHERE c.student_id={student} AND (c.deleted_at IS NOT NULL)={deleted}
            GROUP BY c.student_id,c.id
            ORDER BY c.deleted_at DESC, max(e.updated_at) DESC, c.id LIMIT 21 OFFSET {(page - 1) * 20}
            """).ToListAsync(ct);

    internal enum VisibilityResult { Success, Missing, Busy }

    internal async Task<VisibilityResult> SetDeletedAsync(Guid student, Guid conversation, bool deleted,
        Guid actor, string? reason, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockStudentAsync(student, ct)) return VisibilityResult.Missing;
        var state = await db.Database.SqlQuery<bool>($"""
            SELECT deleted_at IS NOT NULL AS "Value" FROM tutoring_conversation
            WHERE student_id={student} AND id={conversation}
            """).ToListAsync(ct);
        if (state.Count == 0) return VisibilityResult.Missing;
        if (state[0] == deleted) return VisibilityResult.Success;

        if (deleted)
        {
            await ExpireAsync(student, ct);
            if (await db.Database.SqlQuery<Guid>($"""
                SELECT id AS "Value" FROM tutoring_execution
                WHERE student_id={student} AND conversation_id={conversation} AND status='running'
                """).AnyAsync(ct)) return VisibilityResult.Busy;
        }

        // Do not re-open a pending title request on restore, even if its callback arrives late.
        await db.Database.ExecuteSqlAsync($"""
            WITH change AS (
                INSERT INTO tutoring_conversation_audit(student_id,conversation_id,action,actor_id,occurred_at,reason)
                VALUES ({student},{conversation},{(deleted ? "delete" : "restore")},{actor},clock_timestamp(),{reason})
                RETURNING occurred_at, actor_id, reason
            )
            UPDATE tutoring_conversation SET
                deleted_at=CASE WHEN {deleted} THEN change.occurred_at END,
                deleted_by=CASE WHEN {deleted} THEN change.actor_id END,
                delete_reason=CASE WHEN {deleted} THEN change.reason END,
                title_pending_until=NULL
            FROM change WHERE student_id={student} AND id={conversation}
            """, ct);
        await tx.CommitAsync(ct);
        return VisibilityResult.Success;
    }
}
