#!/usr/bin/env python3
"""Transfer, verify or return complete student vocabulary histories, without logging learner content."""
import argparse
import hashlib
import json
import os
import sys
from uuid import UUID, uuid4

import psycopg
from psycopg import sql

from history import HandoffError, copy_history, digest, inspect, stream, validate_ownership
from retirement import retire


def one(db, query, params=()):
    return db.execute(query, params).fetchone()


def configure(db, schema):
    db.execute(sql.SQL("SET search_path TO {}").format(sql.Identifier(schema)))
    db.execute("SET TIME ZONE 'UTC'")
    db.execute("SET DateStyle='ISO, YMD'")
    db.execute("SET extra_float_digits=3")
    db.execute("SET client_encoding='UTF8'")
    db.execute("SET IntervalStyle='postgres'")


def handoff(local, remote, layouts, student, to_remote, store_id):
    # Serialize operators, but hold the request-wide locks only while draining in-flight calls
    # and publishing a fence. During the bulk copy, only this learner's requests wait.
    local.execute("SELECT pg_advisory_lock(72786553492055145)")
    try:
        with local.transaction():
            local.execute("SELECT pg_advisory_xact_lock(72786553492055144)")
            if not one(local, "SELECT id FROM student_profile WHERE id=%s FOR KEY SHARE", (student,)):
                raise HandoffError("Unknown student.")
            local.execute("INSERT INTO learning_destination(singleton,store_id) VALUES(true,%s) ON CONFLICT DO NOTHING", (store_id,))
            bound, generation, pending, operation, direction = one(local, """
                SELECT store_id,generation,pending_student,pending_operation,pending_remote FROM learning_destination
            """)
            if bound != store_id:
                raise HandoffError("Student is bound to another Lexarbor store.")
            route = one(local, "SELECT remote,frozen_digest FROM learning_student_route WHERE student_id=%s", (student,))
            was_remote, previous = route or (False, None)
            if pending and (pending != student or direction != to_remote):
                raise HandoffError("Resume the pending transfer before starting another one.")
            if not pending and was_remote == to_remote:
                return
            operation = operation or uuid4()
            if not pending:
                local.execute("""UPDATE learning_destination SET pending_student=%s,pending_operation=%s,pending_remote=%s""",
                              (student, operation, to_remote))
        # Revoke delayed requests from the previous generation before reading the authoritative
        # snapshot. Other learners' gateways accept either generation during this handoff.
        with remote.transaction():
            remote.execute("SELECT pg_advisory_xact_lock(hashtextextended(current_schema(),79193))")
            current, actual_store = one(remote, "SELECT generation,store_id FROM learning_schema_version WHERE version=2")
            if actual_store != store_id or current not in (generation, operation):
                raise HandoffError("Store generation mismatch. Check the recovery point.")
            remote.execute("UPDATE learning_schema_version SET generation=%s", (operation,))
        try:
            with local.transaction(), remote.transaction():
                if to_remote:
                    remote.execute("INSERT INTO learner_identity(id) VALUES(%s) ON CONFLICT DO NOTHING", (student,))
                    fingerprint = copy_history(local, remote, layouts, student, previous)
                else:
                    fingerprint = copy_history(remote, local, layouts, student, previous)
                # Context managers commit remote first. A lost acknowledgement leaves the
                # independently committed intent in place. Resuming verifies every row again.
                local.execute("""INSERT INTO learning_student_route(student_id,remote,frozen_digest) VALUES(%s,%s,%s)
                    ON CONFLICT(student_id) DO UPDATE SET remote=excluded.remote,frozen_digest=excluded.frozen_digest,provision=false""",
                              (student, to_remote, fingerprint))
                release_intent(local, operation)
        except (HandoffError, psycopg.IntegrityError):
            # These errors precede an accepted copy. Both transactions rolled back. Keep
            # the old writer and its original fingerprint, even if a foreign row conflicts.
            release_intent(local, operation)
            raise
    finally:
        local.execute("SELECT pg_advisory_unlock(72786553492055145)")


def release_intent(local, operation):
    local.execute("""UPDATE learning_destination SET generation=%s,pending_student=NULL,
                     pending_operation=NULL,pending_remote=NULL WHERE pending_operation=%s""", (operation, operation))


def inventory(local, remote, layouts, student):
    """Emit operator evidence without learner content or credentials."""
    evidence = {}
    for name, db in (("student",local), ("lexarbor",remote)):
        with db.transaction():
            db.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY")
            tables = {}
            for table, layout in layouts.items():
                if student:
                    sha = hashlib.sha256()
                    count = 0
                    for row in stream(db,table,layout,student):
                        sha.update(row)
                        count += 1
                    tables[table] = {"rows": count, "sha256": sha.hexdigest()}
                else:
                    tables[table] = one(db, sql.SQL("SELECT count(*) FROM {}").format(sql.Identifier(table)))[0]
            evidence[name] = tables
    print(json.dumps(evidence, sort_keys=True))


def run(args):
    schema = "learn_" + hashlib.sha256(args.caller.encode()).hexdigest()[:48]
    with psycopg.connect(os.environ["RUOYU_LEARNING_SOURCE_DSN"], autocommit=True) as local, \
         psycopg.connect(os.environ["LEXARBOR_LEARNING_TARGET_DSN"], autocommit=True) as remote:
        configure(local, "public")
        configure(remote, schema)
        if one(remote, "SELECT store_id FROM learning_schema_version WHERE version=2") != (args.store_id,):
            raise HandoffError("The authenticated HTTP store and destination database differ.")
        if args.action == "retire-local":
            if not args.all:
                raise HandoffError("Retirement affects the entire Student database. Specify --all.")
            retire(local, remote, args.store_id)
            print("Local vocabulary tables retired.")
            return
        if one(local, "SELECT to_regclass('public.learning_history_retirement') IS NOT NULL")[0]:
            raise HandoffError("Local vocabulary history has been retired. See LearningHandoff.md for recovery.")
        layouts = inspect(local)
        if layouts != inspect(remote):
            raise HandoffError("Vocabulary columns, types or primary keys differ. Preserve any unrecognized fields.")
        if not one(local, "SELECT 1 FROM learning_destination"):
            if one(local, "SELECT 1 FROM vocab_review_log WHERE id >= 4611686018427387904 LIMIT 1") or one(local, """
                    SELECT 1 FROM pg_sequences WHERE schemaname=current_schema()
                    AND sequencename='vocab_review_log_id_seq' AND last_value >= 4611686018427387903"""):
                raise HandoffError("The source already uses the reserved review-ID range. Both stores must use disjoint sequences.")
        validate_ownership(local)
        if args.action == "preflight":
            return
        if args.action == "inventory":
            inventory(local,remote,layouts,args.student)
            return
        if args.action == "resume":
            pending = one(local, "SELECT pending_student,pending_remote FROM learning_destination WHERE pending_student IS NOT NULL")
            if pending:
                handoff(local, remote, layouts, *pending, args.store_id)
            return
        if args.action in ("enroll-new", "enroll-local"):
            with local.transaction():
                local.execute("SELECT pg_advisory_xact_lock(72786553492055144)")
                if not one(local, """SELECT 1 FROM learning_destination WHERE store_id=%s AND generation IS NOT NULL
                                      AND pending_student IS NULL""", (args.store_id,)):
                    raise HandoffError("Complete and verify the first transfer before enrolling new learners.")
                local.execute("LOCK TABLE student_profile IN SHARE ROW EXCLUSIVE MODE")
                local.execute("UPDATE learning_destination SET enroll_new=%s", (args.action == "enroll-new",))
            return
        if args.student:
            students = [args.student]
        elif args.all:
            students = [row[0] for row in local.execute("SELECT id FROM student_profile ORDER BY id")]
        else:
            raise HandoffError("Select --student or --all.")
        for student in students:
            if args.action == "verify":
                with local.transaction(), remote.transaction():
                    local.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY")
                    remote.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY")
                    if digest(local, layouts, student) != digest(remote, layouts, student):
                        raise HandoffError("Learner histories differ at the compared snapshots.")
            else:
                handoff(local, remote, layouts, student, args.action == "migrate", args.store_id)
        print(f"Verified or processed {len(students)} learner(s).")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["preflight", "inventory", "verify", "migrate", "rollback", "resume", "enroll-new", "enroll-local", "retire-local"])
    parser.add_argument("--caller", required=True)
    parser.add_argument("--store-id", required=True, type=UUID)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--student", type=UUID)
    group.add_argument("--all", action="store_true")
    try:
        run(parser.parse_args())
    except (HandoffError, KeyError) as err:
        sys.exit(str(err))
    except psycopg.Error as err:
        sys.exit(f"PostgreSQL operation failed ({err.sqlstate or 'connection'}). Inspect the transfer state and resume.")
