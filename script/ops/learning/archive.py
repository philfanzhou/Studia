#!/usr/bin/env python3
"""Import historical evidence from a restored Student or Homework backup into the learner's audit archive."""
import argparse
import hashlib
import json
import os
import sys
from uuid import UUID

import psycopg
from psycopg import sql

from history import HandoffError, OWNERS
from transfer import configure, one

HOMEWORK = {"homework": "t.student_id"}
for child in ("homework_detail", "homework_daily_submission", "homework_annotation", "homework_process_log"):
    HOMEWORK[child] = "(SELECT h.student_id FROM homework h WHERE h.id=t.homework_id AND h.homework_type='VocabularyPlan')"


def accumulate(h, payload):
    data = payload.encode("utf-8")
    h.update(len(data).to_bytes(8, "big"))
    h.update(data)


def archive_table(backup, target, kind, table, owner, student, snapshot):
    columns = list(backup.execute("""
        SELECT attname,format_type(atttypid,atttypmod) FROM pg_attribute
        WHERE attrelid=%s::regclass AND attnum>0 AND NOT attisdropped ORDER BY attnum
    """, (table,)))
    desc = json.dumps(columns, ensure_ascii=False)
    identity = (student, snapshot, kind + "." + table)
    previous = one(target, """SELECT columns_json,row_count,sha256 FROM learner_archive_set
        WHERE student_id=%s AND snapshot_id=%s AND relation_name=%s""", identity)
    query = sql.SQL("SELECT row_to_json(t)::text AS payload FROM {} t WHERE {}=%s").format(sql.Identifier(table),sql.SQL(owner))
    if table == "homework":
        query += sql.SQL(" AND t.homework_type='VocabularyPlan'")
    # Sorting the canonical full row also retains duplicates in old schemas without a primary key.
    query += sql.SQL(' ORDER BY row_to_json(t)::text COLLATE "C"')
    h = hashlib.sha256()
    count = 0
    with backup.cursor(name="historical_rows") as rows:
        rows.execute(query,(student,))
        if previous:
            for (payload,) in rows:
                accumulate(h,payload)
                count += 1
        else:
            target.execute("INSERT INTO learner_archive_set VALUES (%s,%s,%s,%s,0,'')", (*identity,desc))
            with target.cursor().copy("COPY learner_archive_row FROM STDIN") as sink:
                for (payload,) in rows:
                    count += 1
                    accumulate(h,payload)
                    sink.write_row((*identity,count,payload))
            target.execute("""UPDATE learner_archive_set SET row_count=%s,sha256=%s
                WHERE student_id=%s AND snapshot_id=%s AND relation_name=%s""",(count,h.hexdigest(),*identity))
    if previous and previous != (desc,count,h.hexdigest()):
        raise HandoffError("This snapshot ID already identifies different history.")
    stored = hashlib.sha256()
    stored_count = 0
    with target.cursor(name="verified_rows") as rows:
        rows.execute("""SELECT payload FROM learner_archive_row WHERE student_id=%s AND snapshot_id=%s
            AND relation_name=%s ORDER BY ordinal""",identity)
        for (payload,) in rows:
            accumulate(stored,payload)
            stored_count += 1
    if (stored_count,stored.digest()) != (count,h.digest()):
        raise HandoffError("Archived history verification failed.")


def run(args):
    with psycopg.connect(os.environ["LEARNING_BACKUP_DSN"], autocommit=True) as backup, \
         psycopg.connect(os.environ["LEXARBOR_LEARNING_TARGET_DSN"], autocommit=True) as target:
        configure(backup,"public")
        configure(target,"learn_"+hashlib.sha256(args.caller.encode()).hexdigest()[:48])
        with backup.transaction():
            backup.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY")
            if one(target,"SELECT store_id FROM learning_schema_version WHERE version=2") != (args.store_id,):
                raise HandoffError("Archive target differs from the authenticated learner store.")
            tables = OWNERS if args.kind == "student" else HOMEWORK
            present = {r[0] for r in backup.execute("SELECT tablename FROM pg_tables WHERE schemaname=current_schema()")}
            if args.kind == "student" and any(t.startswith("vocab_") and t not in tables for t in present):
                raise HandoffError("Unrecognized historical vocabulary table. Inspect its owner before import.")
            if not set(tables).intersection(present):
                raise HandoffError("No matching history tables in this backup.")
            students = [args.student] if args.student else [r[0] for r in target.execute("SELECT id FROM learner_identity ORDER BY id")]
            if not args.student:
                enrolled = set(students)
                for table, owner in tables.items():
                    if table not in present:
                        continue
                    query = sql.SQL("SELECT DISTINCT {} AS student FROM {} t").format(sql.SQL(owner), sql.Identifier(table))
                    if args.kind == "homework":
                        if table == "homework":
                            query += sql.SQL(" WHERE t.homework_type='VocabularyPlan'")
                        else:
                            query += sql.SQL(" WHERE EXISTS (SELECT FROM homework h WHERE h.id=t.homework_id AND h.homework_type='VocabularyPlan')")
                    if any(row[0] not in enrolled for row in backup.execute(query)):
                        raise HandoffError("Backup contains history without an enrolled learner in " + table +
                                           ". Reconcile ownership or import the verified learners individually.")
            for student in students:
                with target.transaction():
                    if not one(target, "SELECT id FROM learner_identity WHERE id=%s FOR UPDATE", (student,)):
                        raise HandoffError("Import the learner before attaching historical evidence.")
                    relations = {args.kind + "." + name for name in tables.keys() & present}
                    previous = {row[0] for row in target.execute("""
                        SELECT relation_name FROM learner_archive_set
                        WHERE student_id=%s AND snapshot_id=%s AND split_part(relation_name,'.',1)=%s
                        """, (student, args.snapshot_id, args.kind))}
                    if previous and previous != relations:
                        raise HandoffError("The same snapshot ID contains a different set of relations.")
                    for table, owner in tables.items():
                        if table in present:
                            archive_table(backup,target,args.kind,table,owner,student,args.snapshot_id)
    print(f"Verified {len(students)} learner archive(s).")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--caller", required=True)
    p.add_argument("--store-id", type=UUID, required=True)
    p.add_argument("--snapshot-id", type=UUID, required=True)
    p.add_argument("--kind", choices=("student","homework"), required=True)
    group = p.add_mutually_exclusive_group(required=True)
    group.add_argument("--student", type=UUID)
    group.add_argument("--all-enrolled", action="store_true")
    try:
        run(p.parse_args())
    except (HandoffError,KeyError) as err:
        sys.exit(str(err))
    except psycopg.Error as err:
        sys.exit(f"Archive transaction failed ({err.sqlstate or 'connection'}).")
