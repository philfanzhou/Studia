"""Exercise the mixed-ownership Student handoff build (7ae1659d) and Lexarbor on isolated databases."""
import argparse
import concurrent.futures
import datetime
import hashlib
from contextlib import redirect_stdout
from io import StringIO
import json
import os
from pathlib import Path
import sys
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen
from uuid import UUID, uuid4

import psycopg

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "script/ops/learning"))
import transfer
import archive


def request(url, method="GET", body=None, key=None):
    headers = {"Content-Type": "application/json"}
    if key:
        headers["X-Api-Key"] = key
    data = json.dumps(body, default=str).encode() if body is not None else None
    with urlopen(Request(url, data=data, method=method, headers=headers), timeout=30) as response:
        raw = response.read()
        return json.loads(raw) if raw else None


def seed(db, student, plan):
    question, answered, item, option = (uuid4() for _ in range(4))
    db.execute("INSERT INTO student_profile VALUES (%s,'Synthetic learner',1,now(),now())", (student,))
    db.execute("""INSERT INTO vocab_plan VALUES (%s,%s,'book',null,5,2,%s,3,current_date-10,5,3,
        now()-interval '10 days',now()-interval '1 day','[{"bookId":"book","unitIds":null}]')""",
               (plan,student,uuid4()))
    db.execute("""INSERT INTO vocab_plan_change VALUES(%s,%s,1,NULL,'create',NULL,'{}',now())""", (uuid4(),plan))
    db.execute("""INSERT INTO vocab_plan_day(plan_id,local_date,new_words_target,new_words_learned,due_in_scope,
        reviewed_in_scope,completed_at,version,created_at,updated_at,daily_tasks)
        VALUES (%s,current_date-2,1,1,'[]','[]',now()-interval '2 days',4,now(),now(),NULL)""", (plan,))
    db.execute("""INSERT INTO vocab_plan_legacy_history VALUES(%s,%s,%s,3,now()-interval '30 days',
        now()-interval '20 days',NULL,NULL,jsonb_build_array(jsonb_build_object('date',current_date-22)),now())""",
               (uuid4(),student,plan))
    db.execute("""INSERT INTO vocab_memory_card VALUES (%s,'apple','fruit',2,5.3,2.1,now()-interval '1 day',
        4,1,now()-interval '2 days',now()-interval '10 days',%s,NULL,4)""", (student,plan))
    db.execute("""INSERT INTO vocab_review_log(student_id,word_key,meaning_key,rating,reviewed_at,stability_after,
        difficulty_after,due_after,elapsed_days) VALUES(%s,'apple','fruit',2,now(),5.3,2.1,now(),1)""", (student,))
    for q in (question,answered):
        db.execute("""INSERT INTO vocab_issued_question(id,student_id,kind,word_key,meaning_key,word_id,meaning_id,
            book_id,direction,prompt,options_snapshot,correct_option_id,issued_at,expires_at)
            VALUES(%s,%s,2,'apple','fruit','historical-word','historical-meaning','retired-book',1,'apple',%s,%s,
              now(),now()+interval '1 hour')""", (q,student,json.dumps([{"optionId":option.hex,"text":"fruit"}]),option))
    db.execute("UPDATE vocab_issued_question SET answered_at=now() WHERE id=%s", (answered,))
    db.execute("""INSERT INTO vocab_attempt(issued_question_id,result,selected_option_id,elapsed_ms,rating,
        answered_at,local_date) VALUES (%s,1,%s,1200,3,now(),current_date)""", (answered,option))
    db.execute("""INSERT INTO vocab_notebook_item(id,student_id,word_key,meaning_key,word,meaning,status,book_id,
        word_id,meaning_id,added_by,added_by_teacher_id,added_at,updated_at)
        VALUES (%s,%s,'sample','example','sample','example',1,'b','w','m',2,%s,now(),now())""",
               (item,student,uuid4()))
    for i in range(2):
        db.execute("""INSERT INTO vocab_notebook_family_source VALUES(%s,%s,'base','base',%s,
            'derived_noun','outgoing',NULL,'','','w','m','b')""", (uuid4(),item,f"base-{i}"))
    return question, option


def historical_archive(local, remote, caller, store, student):
    os.environ["LEARNING_BACKUP_DSN"] = os.environ["RUOYU_LEARNING_SOURCE_DSN"]
    args = argparse.Namespace(kind="student", caller=caller, store_id=store,
                              student=student, snapshot_id=uuid4())
    archive.run(args)
    archive.run(args)
    count = transfer.one(remote, "SELECT count(*) FROM learner_archive_set WHERE student_id=%s AND snapshot_id=%s",
                         (student, args.snapshot_id))[0]
    assert count == 10
    # A restored pre-retirement Homework schema can contain evidence that the current
    # Student tables could never reconstruct, including child records and arbitrary JSON.
    local.execute("CREATE TABLE IF NOT EXISTS homework (id uuid PRIMARY KEY,student_id uuid,homework_type text)")
    local.execute("CREATE TABLE IF NOT EXISTS homework_detail (homework_id uuid, original jsonb)")
    homework = uuid4()
    local.execute("INSERT INTO homework VALUES (%s,%s,'VocabularyPlan'),(%s,%s,'Other')",
                  (homework,student,uuid4(),student))
    local.execute("INSERT INTO homework_detail VALUES (%s,%s::jsonb)", (homework,json.dumps({"old": True})))
    args.kind = "homework"
    args.snapshot_id = uuid4()
    archive.run(args)
    archive.run(args)
    assert transfer.one(remote, "SELECT sum(row_count) FROM learner_archive_set WHERE snapshot_id=%s",
                        (args.snapshot_id,))[0] == 2
    local.execute("UPDATE homework_detail SET original=to_jsonb(42) WHERE homework_id=%s", (homework,))
    try:
        archive.run(args)
    except archive.HandoffError:
        pass
    else:
        raise AssertionError("Conflicting backup reused an existing snapshot ID.")


def fresh_learning(local, remote, api, caller, store, today):
    # New profiles must provision once and generate real Lexarbor catalog questions.
    student = uuid4()
    args = argparse.Namespace(action="enroll-new",caller=caller,store_id=store,student=None,all=False)
    transfer.run(args)
    try:
        local.execute("INSERT INTO student_profile VALUES (%s,'Synthetic new learner',1,now(),now())", (student,))
    finally:
        args.action = "enroll-local"
        transfer.run(args)
    book = "rehearsal-book"
    remote.execute("""INSERT INTO public.vocabulary_book(id,book_name,display_order,status,created_at,updated_at)
        VALUES (%s,'Synthetic rehearsal book',1,true,now(),now()) ON CONFLICT(id) DO NOTHING""", (book,))
    for word in ("synthetica","syntheticb","syntheticc","syntheticd","synthetice"):
        remote.execute("""INSERT INTO public.vocabulary(id,word,created_at,updated_at)
            VALUES (%s,%s,now(),now()) ON CONFLICT(id) DO NOTHING""",(word,word))
        remote.execute("""INSERT INTO public.vocabulary_meaning(id,vocabulary_id,book_id,meaning,created_at,updated_at)
            VALUES (%s,%s,%s,%s,now(),now()) ON CONFLICT(id) DO NOTHING""",(word,word,book,"meaning "+word))
    base = api+f"/students/{student}"
    date_query = f"?localDate={today}&tzOffsetMinutes=480"
    assert request(base+"/plans","POST",{"actor":{"type":"teacher","teacherId":uuid4()},
                                         "bookId":book,"dailyNewWords":2})["success"]
    snapshot = request(base+"/today"+date_query)
    assert snapshot["success"] and request(base+"/today"+date_query) == snapshot
    question = request(base+"/questions/next"+date_query,"POST",{"mode":"new"})["data"]
    assert question["status"] == "question"
    assert transfer.one(remote,"SELECT count(*) FROM vocab_issued_question WHERE student_id=%s",(student,))[0] >= 1
    args.action, args.student = "rollback", student
    transfer.run(args)
    assert request(base+"/today"+date_query) == snapshot
    assert transfer.one(local,"SELECT count(*) FROM vocab_issued_question WHERE student_id=%s",(student,))[0] >= 1


def retire_fixture(local, remote, caller, store):
    args = argparse.Namespace(action="enroll-new", caller=caller, store_id=store, student=None, all=True)
    transfer.run(args)
    args.action = "migrate"
    transfer.run(args)
    with remote.transaction(force_rollback=True):
        remote.execute("UPDATE vocab_attempt SET elapsed_ms=elapsed_ms+1")
        try:
            transfer.retire(local, remote, store)
        except transfer.HandoffError as error:
            assert "vocab_attempt" in str(error)
        else:
            raise AssertionError("Retirement accepted a changed historical answer.")
    assert len(transfer.inspect(local)) == 10
    args.action = "retire-local"
    transfer.run(args)
    transfer.run(args)
    assert not local.execute("SELECT 1 FROM pg_tables WHERE schemaname='public' AND left(tablename,6)='vocab_'").fetchone()


def main():
    local_url = os.environ.get("STUDENT_FIXTURE_URL","http://fixture-student:5005")
    lex_url = os.environ.get("LEXARBOR_FIXTURE_URL","http://fixture-lex:5008")
    student, plan, other, other_plan = (uuid4() for _ in range(4))
    key = os.environ["Lexarbor__Learning__ApiKey"]
    caller = "synthetic"
    with psycopg.connect(os.environ["RUOYU_LEARNING_SOURCE_DSN"], autocommit=True) as local, \
         psycopg.connect(os.environ["LEXARBOR_LEARNING_TARGET_DSN"], autocommit=True) as remote:
        if (local.info.dbname,remote.info.dbname) != ("learning_source_fixture","learning_target_fixture"):
            raise RuntimeError("Use the disposable learning_source_fixture and learning_target_fixture databases.")
        remote.execute("""INSERT INTO business_api_key(id,secret_hash,caller_id,catalog,meaning_submissions,learning,created_at_unix_ms)
            VALUES (%s,%s,%s,false,false,true,1) ON CONFLICT (secret_hash) DO NOTHING""",
                       (str(uuid4()),hashlib.sha256(key.encode()).hexdigest(),caller))
        for scope, name in (("catalog","Lexarbor__ApiKey"), ("meaning-submissions","Lexarbor__Integration__ApiKey")):
            remote.execute("""INSERT INTO business_api_key(id,secret_hash,caller_id,catalog,meaning_submissions,learning,created_at_unix_ms)
                VALUES (%s,%s,%s,%s,%s,false,1) ON CONFLICT(secret_hash) DO NOTHING""",
                (str(uuid4()),hashlib.sha256(os.environ[name].encode()).hexdigest(),scope,scope=="catalog",scope=="meaning-submissions"))
        with local.transaction():
            question, option = seed(local,student,plan)
            seed(local,other,other_plan)
        store = UUID(request(lex_url+"/learning/v1/storage",key=key)["storeId"])
        def move(action):
            transfer.run(argparse.Namespace(action=action,caller=caller,store_id=store,student=student,all=False))
        today = datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=8))).date()
        api = local_url + "/api/vocabulary"
        base = api+f"/students/{student}"
        calendar = base + f"/check-ins?from={today-datetime.timedelta(days=30)}&to={today}"
        batch = api+"/plans/batch-get"
        query = {"planIds":[plan,other_plan]}
        before = request(calendar)
        records = request(batch,"POST",query)["data"]["plans"]
        move("preflight")
        move("migrate")
        move("migrate")
        move("verify")
        evidence = StringIO()
        with redirect_stdout(evidence):
            move("inventory")
        report = json.loads(evidence.getvalue())
        assert report["student"] == report["lexarbor"] and len(report["student"]) == 10
        assert all(table["rows"] > 0 for table in report["student"].values())
        schema = "learn_"+hashlib.sha256(caller.encode()).hexdigest()[:48]
        transfer.configure(remote,schema)
        historical_archive(local,remote,caller,store,student)
        assert request(calendar) == before
        after = request(batch,"POST",query)["data"]["plans"]
        assert sorted(records,key=lambda p:p["id"]) == sorted(after,key=lambda p:p["id"])
        answer = {"studentId":student,"optionId":option,"elapsedMs":1000,"localDate":str(today),"tzOffsetMinutes":480}
        def submit():
            return request(api+f"/questions/{question}/answer","POST",answer)
        with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
            replies = list(pool.map(lambda _:submit(),range(2)))
        assert replies[0] == replies[1] and replies[0]["success"]
        assert local.execute("SELECT count(*) FROM vocab_attempt WHERE issued_question_id=%s",(question,)).fetchone()[0]==0
        divergent = uuid4()
        local.execute("INSERT INTO vocab_plan_change VALUES(%s,%s,1,NULL,'create',NULL,'{}',now())",(divergent,plan))
        try:
            move("rollback")
        except transfer.HandoffError:
            assert transfer.one(local,"SELECT 1 FROM vocab_plan_change WHERE id=%s",(divergent,))
            assert transfer.one(local,"SELECT remote FROM learning_student_route WHERE student_id=%s",(student,))[0]
        else:
            raise AssertionError("Independent edits to the inactive copy were overwritten.")
        local.execute("DELETE FROM vocab_plan_change WHERE id=%s",(divergent,))
        move("rollback")
        move("verify")
        assert request(calendar) == before
        assert submit() == replies[0]
        assert local.execute("SELECT reps FROM vocab_memory_card WHERE student_id=%s",(student,)).fetchone()[0]==5
        assert local.execute("SELECT count(*) FROM vocab_review_log WHERE student_id=%s AND state_before IS NULL",(student,)).fetchone()[0]==1
        # Simulate loss of the target-commit acknowledgement after copying but before
        # the source commits its route. A fresh operator connection must finish the handoff.
        interrupted = uuid4()
        with local.transaction():
            local.execute("UPDATE learning_destination SET pending_student=%s,pending_operation=%s,pending_remote=true",
                          (student,interrupted))
        # The new source-side fact will reach the target before source routing is published.
        local.execute("INSERT INTO vocab_plan_change VALUES(%s,%s,1,NULL,'create',NULL,'{}',now())",(uuid4(),plan))
        previous_generation = transfer.one(remote,"SELECT generation FROM learning_schema_version")[0]
        remote.execute("UPDATE learning_schema_version SET generation=%s",(interrupted,))
        previous_digest = transfer.one(local,"SELECT frozen_digest FROM learning_student_route WHERE student_id=%s",(student,))[0]
        with local.transaction(), remote.transaction():
            transfer.copy_history(local,remote,transfer.inspect(local),student,previous_digest)
        assert request(api+f"/students/{other}/plan")["success"]
        try:
            urlopen(Request(lex_url+f"/learning/v1/learners/{student}",method="DELETE",
                            headers={"X-Api-Key":key,"X-Learning-Generation":str(previous_generation)}),timeout=10)
        except HTTPError as error:
            assert error.code == 409
        else:
            raise AssertionError("A stale writer crossed the cutover.")
        move("resume")
        move("verify")
        assert submit()==replies[0]
        request(local_url+f"/api/students/{student}", "DELETE")
        schema = "learn_"+hashlib.sha256(caller.encode()).hexdigest()[:48]
        transfer.configure(remote,schema)
        for _ in range(30):
            if not remote.execute("SELECT id FROM learner_identity WHERE id=%s",(student,)).fetchone():
                break
            time.sleep(1)
        else:
            raise AssertionError("Remote learner deletion did not complete.")
        assert not transfer.one(remote,"SELECT 1 FROM learner_archive_set WHERE student_id=%s",(student,))
        fresh_learning(local,remote,api,caller,store,today)
        query = {"planIds": [other_plan, uuid4()]}
        batch_before = request(batch, "POST", query)
        retire_fixture(local, remote, caller, store)
        assert request(batch, "POST", query) == batch_before
        assert request(api+f"/students/{other}/plan")["success"]
    print("Verified ten live tables, historical backups, mixed reads, concurrent answers, rollback, recovery and deletion.")


if __name__ == "__main__":
    main()
