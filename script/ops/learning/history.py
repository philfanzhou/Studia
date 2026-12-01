"""Lossless, bounded-memory transfer of one learner's rows between PostgreSQL stores."""

import hashlib
from dataclasses import dataclass

from psycopg import sql


# Parent tables precede their children. Every projection includes every stored column.
OWNERS = {
    "vocab_plan": "t.student_id",
    "vocab_memory_card": "t.student_id",
    "vocab_notebook_item": "t.student_id",
    "vocab_plan_legacy_history": "t.student_id",
    "vocab_plan_change": "(SELECT p.student_id FROM vocab_plan p WHERE p.id=t.plan_id)",
    "vocab_plan_day": "(SELECT p.student_id FROM vocab_plan p WHERE p.id=t.plan_id)",
    "vocab_issued_question": "t.student_id",
    "vocab_attempt": "(SELECT q.student_id FROM vocab_issued_question q WHERE q.id=t.issued_question_id)",
    "vocab_review_log": "t.student_id",
    "vocab_notebook_family_source": "(SELECT n.student_id FROM vocab_notebook_item n WHERE n.id=t.notebook_item_id)",
}


# Parent-ID predicates allow PostgreSQL to start with this learner's parents and
# use the child foreign-key index, including on large historical attempt tables.
FILTERS = {table: owner + "=%s" for table, owner in OWNERS.items()}
FILTERS.update({
    "vocab_plan_change": "t.plan_id IN (SELECT id FROM vocab_plan WHERE student_id=%s)",
    "vocab_plan_day": "t.plan_id IN (SELECT id FROM vocab_plan WHERE student_id=%s)",
    "vocab_attempt": "t.issued_question_id IN (SELECT id FROM vocab_issued_question WHERE student_id=%s)",
    "vocab_notebook_family_source": "t.notebook_item_id IN (SELECT id FROM vocab_notebook_item WHERE student_id=%s)",
})


class HandoffError(Exception):
    pass


@dataclass(frozen=True)
class Layout:
    columns: tuple
    key: tuple

    @property
    def projection(self):
        return sql.SQL(", ").join(sql.Identifier("t", name) for name, _ in self.columns)

    @property
    def order(self):
        types = dict(self.columns)
        return sql.SQL(", ").join(
            sql.Identifier("t", name) + (sql.SQL(' COLLATE "C"') if types[name] == "text" else sql.SQL(""))
            for name in self.key
        )


def inspect(connection):
    tables = set(row[0] for row in connection.execute("""
        SELECT tablename FROM pg_tables WHERE schemaname=current_schema()
          AND left(tablename,6)='vocab_'
    """))
    if tables != set(OWNERS):
        raise HandoffError("Unrecognized or missing vocabulary tables: " + ", ".join(sorted(tables ^ set(OWNERS))))
    layouts = {}
    for table in OWNERS:
        columns = tuple(connection.execute("""
            SELECT attname, format_type(atttypid,atttypmod)
            FROM pg_attribute WHERE attrelid=%s::regclass AND attnum>0 AND NOT attisdropped
            ORDER BY attname COLLATE "C"
        """, (table,)))
        key = tuple(row[0] for row in connection.execute("""
            SELECT a.attname FROM pg_index i CROSS JOIN LATERAL unnest(i.indkey) WITH ORDINALITY k(n,pos)
            JOIN pg_attribute a ON a.attnum=k.n WHERE a.attrelid=i.indrelid AND i.indrelid=%s::regclass
            AND i.indisprimary ORDER BY k.pos
        """, (table,)))
        if not key:
            raise HandoffError("Missing primary key on " + table)
        layouts[table] = Layout(columns, key)
    return layouts


def stream(connection, table, layout, student):
    statement = sql.SQL("COPY (SELECT {} FROM {} t WHERE {} ORDER BY {}) TO STDOUT").format(
        layout.projection, sql.Identifier(table), sql.SQL(FILTERS[table]), layout.order)
    with connection.cursor().copy(statement, (student,)) as source:
        yield from source


def digest(connection, layouts, student):
    result = hashlib.sha256()
    has_rows = False
    for table, layout in layouts.items():
        result.update(table.encode() + b"\0")
        result.update(repr(layout).encode() + b"\0")
        for data in stream(connection, table, layout, student):
            result.update(data)
            has_rows = True
        result.update(b"\0")
    return result.hexdigest(), has_rows


def copy_history(source, destination, layouts, student, previous):
    before, populated = digest(destination, layouts, student)
    expected, _ = digest(source, layouts, student)
    if before == expected:
        return expected
    if before != previous and (previous is not None or populated):
        raise HandoffError("The inactive store has independent changes. Both histories were retained.")
    for table in reversed(OWNERS):
        statement = sql.SQL("DELETE FROM {} t WHERE {}").format(sql.Identifier(table), sql.SQL(FILTERS[table]))
        destination.execute(statement, (student,))
    for table, layout in layouts.items():
        names = sql.SQL(", ").join(sql.Identifier(name) for name, _ in layout.columns)
        statement = sql.SQL("COPY {} ({}) FROM STDIN").format(sql.Identifier(table), names)
        with destination.cursor().copy(statement) as sink:
            for data in stream(source, table, layout, student):
                sink.write(data)
    actual, _ = digest(destination, layouts, student)
    if actual != expected:
        raise HandoffError("Full-row verification failed.")
    return actual


def validate_ownership(source):
    for table, owner in OWNERS.items():
        invalid = sql.SQL("SELECT EXISTS (SELECT FROM {} t WHERE NOT EXISTS "
                          "(SELECT FROM student_profile s WHERE s.id={}))").format(
                              sql.Identifier(table), sql.SQL(owner))
        if source.execute(invalid).fetchone()[0]:
            raise HandoffError("Unattributable historical rows in " + table)
    if source.execute("""SELECT EXISTS (SELECT FROM vocab_issued_question q JOIN vocab_plan p ON p.id=q.plan_id
                          WHERE p.student_id<>q.student_id)""").fetchone()[0]:
        raise HandoffError("A saved question and its plan belong to different learners.")
