"""Permanently retire the inactive Student vocabulary tables after a complete handoff."""
from psycopg import sql

from history import HandoffError, OWNERS, digest, inspect, validate_ownership


def verify_retained_rows(local, remote, layouts):
    # Mutable rows can advance after cutover. Require their original keys and owners.
    # For append-only evidence also compare the entire ordered projection.
    immutable = {"vocab_attempt", "vocab_review_log", "vocab_plan_change", "vocab_plan_legacy_history"}
    for table, layout in layouts.items():
        keys = sql.SQL(", ").join(sql.Identifier("t", k) for k in layout.key)
        projection = sql.SQL("{}, {}").format(keys, sql.SQL(OWNERS[table]))
        if table in immutable:
            projection += sql.SQL(", ROW({})::text").format(layout.projection)
        select = sql.SQL("SELECT {} FROM {} t").format(projection, sql.Identifier(table))
        placeholders = sql.SQL("({})").format(sql.SQL(", ").join(sql.Placeholder() for _ in layout.key))
        with local.cursor(name="retirement_scan") as cursor:
            cursor.execute(select)
            while rows := cursor.fetchmany(256):
                values = [v for row in rows for v in row[:len(layout.key)]]
                where = sql.SQL(" WHERE ({}) IN ({})").format(keys, sql.SQL(", ").join([placeholders] * len(rows)))
                if set(remote.execute(select + where, values)) != set(rows):
                    raise HandoffError("Missing or changed historical evidence in " + table)


def retire(local, remote, store_id):
    with local.transaction(), remote.transaction():
        for db in (local, remote):
            db.execute("SET LOCAL lock_timeout='5s'")
        # Use the same startup, operator and request gates as Student and transfer.py.
        for lock in (72786553492055101, 72786553492055145, 72786553492055144):
            local.execute("SELECT pg_advisory_xact_lock(%s)", (lock,))
        local.execute("LOCK TABLE student_profile, learning_destination, learning_student_route, learning_delete_outbox IN SHARE ROW EXCLUSIVE MODE")
        row = local.execute("""SELECT generation FROM learning_destination WHERE store_id=%s AND enroll_new
                               AND generation IS NOT NULL AND pending_operation IS NULL""", (store_id,)).fetchone()
        if not row or local.execute("SELECT 1 FROM learning_delete_outbox LIMIT 1").fetchone():
            raise HandoffError("Complete enrollment and drain pending operations before retirement.")
        remote.execute("SELECT pg_advisory_xact_lock(hashtextextended(current_schema(),79193))")
        if remote.execute("SELECT generation FROM learning_schema_version WHERE store_id=%s AND version=2", (store_id,)).fetchone() != row:
            raise HandoffError("Store generation differs from the active destination.")
        if local.execute("SELECT to_regclass('public.learning_history_retirement') IS NOT NULL").fetchone()[0]:
            if local.execute("SELECT 1 FROM pg_tables WHERE schemaname='public' AND left(tablename,6)='vocab_'").fetchone():
                raise HandoffError("Vocabulary tables reappeared after retirement.")
            return
        tables = sql.SQL(", ").join(sql.Identifier(table) for table in OWNERS)
        local.execute(sql.SQL("LOCK TABLE {} IN ACCESS EXCLUSIVE MODE").format(tables))
        remote.execute(sql.SQL("LOCK TABLE learner_identity, {} IN SHARE MODE").format(tables))
        layouts = inspect(local)
        if layouts != inspect(remote):
            raise HandoffError("Source and destination vocabulary schemas differ.")
        validate_ownership(local)
        for student, enrolled, provision, frozen in local.execute("""
                SELECT s.id, r.remote, r.provision, r.frozen_digest FROM student_profile s
                LEFT JOIN learning_student_route r ON r.student_id=s.id"""):
            if not enrolled:
                raise HandoffError("A student still uses local storage.")
            if not provision and not remote.execute("SELECT 1 FROM learner_identity WHERE id=%s", (student,)).fetchone():
                raise HandoffError("A registered learner is missing from the destination.")
            current, populated = digest(local, layouts, student)
            if (frozen is not None or populated) and current != frozen:
                raise HandoffError("Inactive history differs from the verified handoff.")
        verify_retained_rows(local, remote, layouts)
        local.execute("""CREATE TABLE learning_history_retirement (
            singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
            retired_at timestamptz NOT NULL DEFAULT now(), store_id uuid NOT NULL)""")
        local.execute("INSERT INTO learning_history_retirement(store_id) VALUES (%s)", (store_id,))
        local.execute("""ALTER TABLE learning_destination ADD CONSTRAINT learning_retired_enrollment
                         CHECK (enroll_new AND generation IS NOT NULL AND pending_operation IS NULL)""")
        local.execute("ALTER TABLE learning_student_route ADD CONSTRAINT learning_retired_route CHECK (remote)")
        local.execute(sql.SQL("DROP TABLE {} RESTRICT").format(tables))
