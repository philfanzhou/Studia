#!/usr/bin/env python3
"""Synthetic acceptance tests for Student test-result verification; no build, Docker or PostgreSQL required."""
import datetime as dt
import hashlib
import json
import pathlib
import subprocess
import sys
import tempfile
import unittest
import uuid
import xml.etree.ElementTree as ET
import xml.sax.saxutils as xmlutils

ROOT = pathlib.Path(__file__).resolve().parents[2]
TESTS_DIR = ROOT / "tests"
if str(TESTS_DIR) not in sys.path:
    sys.path.insert(0, str(TESTS_DIR))
import run_student_tests as runner
import verify_student_test_results as verifier

NS = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"
COMMIT = "a" * 40
OTHER_COMMIT = "b" * 40
SHARED42 = verifier.SHARED42_TEST
A = "Ruoyu.Study.Student.Domain.Tests.Alpha.First"
B = "Ruoyu.Study.Student.Domain.Tests.Alpha.Second"
C = "Ruoyu.Study.Student.Domain.Tests.Alpha.Third"
TEST_LIST_ID = "8c84fa94-04c1-424b-9868-57a2d4851a1d"


def sha256_file(path):
    return hashlib.sha256(pathlib.Path(path).read_bytes()).hexdigest()


def trx_run_id(path):
    return ET.parse(path).getroot().get("id")


def build_trx(cases, *, code_base, start, finish, run_id=None, root_name="synthetic"):
    normalized = []
    for index, case in enumerate(cases):
        if isinstance(case, str):
            case = {"name": case, "outcome": "Passed"}
        item = dict(case)
        name = item["name"]
        test_id = item.get("test_id") or str(
            uuid.uuid5(uuid.NAMESPACE_URL, f"studia-verifier:{index}:{name}")
        )
        execution_id = item.get("execution_id") or str(
            uuid.uuid5(uuid.NAMESPACE_URL, f"studia-execution:{index}:{test_id}")
        )
        class_name = item.get("class_name", "Ruoyu.Study.Student.Domain.Tests.SyntheticTests")
        method_name = item.get("method_name", name.split("(", 1)[0].rsplit(".", 1)[-1])
        normalized.append(
            {
                "name": name,
                "outcome": item.get("outcome", "Passed"),
                "test_id": test_id,
                "execution_id": execution_id,
                "class_name": class_name,
                "method_name": method_name,
                "start": item.get("start", start),
                "end": item.get("end", finish),
            }
        )

    def stamp(moment):
        return moment.astimezone(dt.timezone.utc).isoformat()

    quote = lambda value: xmlutils.quoteattr(str(value))
    results_xml = "".join(
        f"<UnitTestResult executionId={quote(c['execution_id'])} testId={quote(c['test_id'])} "
        f"testName={quote(c['name'])} outcome={quote(c['outcome'])} duration=\"00:00:01\" "
        f"startTime={quote(stamp(c['start']))} endTime={quote(stamp(c['end']))} />"
        for c in normalized
    )
    definitions_xml = "".join(
        f"<UnitTest id={quote(c['test_id'])} name={quote(c['name'])} "
        f"storage={quote(code_base)}>"
        f"<Execution id={quote(c['execution_id'])} />"
        f"<TestMethod codeBase={quote(code_base)} "
        f"adapterTypeName=\"executor://xunit/VsTestRunner2/netcoreapp\" "
        f"className={quote(c['class_name'])} name={quote(c['method_name'])} />"
        "</UnitTest>"
        for c in normalized
    )
    entries_xml = "".join(
        f"<TestEntry testId={quote(c['test_id'])} executionId={quote(c['execution_id'])} "
        f"testListId={quote(TEST_LIST_ID)} />"
        for c in normalized
    )
    passed = sum(1 for c in normalized if c["outcome"] == "Passed")
    failed = sum(1 for c in normalized if c["outcome"] == "Failed")
    summary_outcome = "Failed" if failed else "Completed"
    return (
        '<?xml version="1.0" encoding="utf-8"?>'
        f"<TestRun id={quote(run_id or uuid.uuid4())} name={quote(root_name)} xmlns=\"{NS}\">"
        f"<Times creation={quote(stamp(start))} queuing={quote(stamp(start))} "
        f"start={quote(stamp(start))} finish={quote(stamp(finish))} />"
        f"<Results>{results_xml}</Results>"
        f"<TestDefinitions>{definitions_xml}</TestDefinitions>"
        f"<TestEntries>{entries_xml}</TestEntries>"
        f"<ResultSummary outcome={quote(summary_outcome)}>"
        f"<Counters total=\"{len(normalized)}\" executed=\"{passed + failed}\" "
        f"passed=\"{passed}\" failed=\"{failed}\" notExecuted=\"0\" error=\"0\" "
        "timeout=\"0\" aborted=\"0\" inconclusive=\"0\" />"
        "</ResultSummary>"
        "</TestRun>"
    )


class Fixture:
    def __init__(self, root, tests):
        self.root = pathlib.Path(root)
        self.tests = list(tests)
        self.now = dt.datetime.now(dt.timezone.utc)
        self.started_at = self.now - dt.timedelta(seconds=20)
        self.finished_at = self.now - dt.timedelta(seconds=1)
        self.report_start = self.now - dt.timedelta(seconds=15)
        self.report_finish = self.now - dt.timedelta(seconds=2)
        self.assembly = (
            self.root / "src" / "Tests" / "bin" / "Release" / "net10.0"
            / "Ruoyu.Study.Student.Domain.Tests.dll"
        )
        self.assembly.parent.mkdir(parents=True)
        self.assembly.write_bytes(b"synthetic-student-test-assembly-v1")
        self.manifest_path = self.root / "verification-manifest.json"

    def write_report(
        self,
        relative_path="results.trx",
        cases=None,
        *,
        start=None,
        finish=None,
        code_base=None,
        raw=None,
    ):
        path = self.root / relative_path
        path.parent.mkdir(parents=True, exist_ok=True)
        if raw is not None:
            path.write_text(raw, encoding="utf-8", newline="\n")
        else:
            if cases is None:
                cases = [{"name": name, "outcome": "Passed"} for name in self.tests]
            xml = build_trx(
                cases,
                code_base=code_base or str(self.assembly),
                start=start or self.report_start,
                finish=finish or self.report_finish,
            )
            path.write_text(xml, encoding="utf-8", newline="\n")
        return sha256_file(path)

    def shard(self, relative_path, number=1, sha=None):
        report = self.root / relative_path
        try:
            run_id = trx_run_id(report)
        except (ET.ParseError, OSError):
            run_id = str(uuid.uuid4())
        return {
            "shard": number,
            "report": relative_path,
            "sha256": sha or sha256_file(report),
            "run_id": run_id,
        }

    def write_manifest(
        self,
        *,
        environments=None,
        tests=None,
        allowed_skips=None,
        shared42_enabled=False,
        commit=COMMIT,
        expected_shards=1,
        assembly_sha256=None,
        started_at=None,
        finished_at=None,
    ):
        tests = list(self.tests if tests is None else tests)
        if assembly_sha256 is None:
            assembly_sha256 = sha256_file(self.assembly)
        if environments is None:
            environments = [{"name": "default", "shards": [self.shard("results.trx")]}]
        manifest = {
            "schema_version": 1,
            "run_id": str(uuid.uuid4()),
            "commit": commit,
            "worktree_clean": True,
            "configuration": "Release",
            "test_project": "src/Tests/Ruoyu.Study.Student.Domain.Tests.csproj",
            "test_assembly": {"path": str(self.assembly), "sha256": assembly_sha256},
            "started_at": (started_at or self.started_at).isoformat(),
            "finished_at": (finished_at or self.finished_at).isoformat(),
            "discovery": {"command": ["dotnet"], "tests": tests, "count": len(tests)},
            "shared42": {"enabled": shared42_enabled},
            "expected_shards_per_environment": expected_shards,
            "environments": environments,
            "allowed_skips": list(allowed_skips or []),
        }
        self.manifest_path.write_text(
            json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8"
        )
        return manifest

    def verify(self, expected_commit=COMMIT, verify_assembly=True):
        return verifier.verify_manifest(
            self.manifest_path,
            expected_commit=expected_commit,
            verify_assembly=verify_assembly,
        )


class StudentTestResultVerifierTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="studia-verifier-")
        self.addCleanup(self.temporary.cleanup)
        self.directory = pathlib.Path(self.temporary.name)

    def fixture(self, name="case", tests=(A, B)):
        return Fixture(self.directory / name, tests)

    def verify_rejected(self, fixture, pattern, **kwargs):
        with self.assertRaises(verifier.InvalidReport) as caught:
            fixture.verify(**kwargs)
        self.assertRegex(str(caught.exception), pattern)
        return caught.exception

    def test_complete_passing_report_is_accepted(self):
        fixture = self.fixture()
        fixture.write_report()
        fixture.write_manifest()
        summary = fixture.verify()
        self.assertEqual(2, summary["expected"])
        self.assertEqual(2, summary["total"])
        self.assertEqual(2, summary["passed"])
        self.assertEqual(0, summary["skipped"])
        self.assertEqual(1, summary["environment_count"])

    def test_empty_report_is_rejected(self):
        fixture = self.fixture()
        fixture.write_report(cases=[])
        fixture.write_manifest()
        self.verify_rejected(fixture, "no test results")

    def test_no_tests_executed_is_rejected(self):
        fixture = self.fixture(tests=(SHARED42,))
        allowed = [
            {"test_name": SHARED42, "reason": "synthetic", "basis": "waived", "waiver": "synthetic"},
        ]
        fixture.write_report(cases=[{"name": SHARED42, "outcome": "NotExecuted"}])
        fixture.write_manifest(allowed_skips=allowed)
        self.verify_rejected(fixture, "no tests were executed")

    def test_missing_one_test_is_rejected(self):
        fixture = self.fixture()
        fixture.write_report(cases=[{"name": A}])
        fixture.write_manifest()
        self.verify_rejected(fixture, "1 missing")

    def test_duplicate_test_result_is_rejected(self):
        with self.subTest("same testId repeated"):
            fixture = self.fixture("same-test-id")
            duplicate_id = str(uuid.uuid4())
            fixture.write_report(
                cases=[
                    {"name": A, "test_id": duplicate_id},
                    {"name": A, "test_id": duplicate_id},
                    {"name": B},
                ]
            )
            fixture.write_manifest()
            self.verify_rejected(fixture, "duplicate test")
        with self.subTest("same total with duplicate name"):
            fixture = self.fixture("same-name")
            fixture.write_report(cases=[{"name": A}, {"name": A}])
            fixture.write_manifest()
            self.verify_rejected(fixture, "unexpected or duplicate")

    def test_same_total_but_different_test_object_is_rejected(self):
        fixture = self.fixture()
        fixture.write_report(cases=[{"name": A}, {"name": C}])
        fixture.write_manifest()
        self.verify_rejected(fixture, "do not match the discovered inventory")

    def test_missing_shard_is_rejected(self):
        fixture = self.fixture("shards")
        first = fixture.write_report("shard-1/results.trx", cases=[{"name": A}])
        second = fixture.write_report("shard-2/results.trx", cases=[{"name": B}])
        first_shard = fixture.shard("shard-1/results.trx", 1, first)
        second_shard = fixture.shard("shard-2/results.trx", 2, second)
        complete = [{"name": "default", "shards": [first_shard, second_shard]}]
        fixture.write_manifest(environments=complete, expected_shards=2)
        self.assertEqual(2, fixture.verify()["total"])

        declared_one = [{"name": "default", "shards": [first_shard]}]
        fixture.write_manifest(environments=declared_one, expected_shards=2)
        self.verify_rejected(fixture, "expected 2 shard report")

        missing_shard = {
            "shard": 2,
            "report": "shard-2/missing.trx",
            "sha256": "0" * 64,
            "run_id": str(uuid.uuid4()),
        }
        missing_file = [{"name": "default", "shards": [first_shard, missing_shard]}]
        fixture.write_manifest(environments=missing_file, expected_shards=2)
        self.verify_rejected(fixture, "missing shard")

    def test_corrupt_report_is_rejected(self):
        with self.subTest("empty file"):
            fixture = self.fixture("empty-file")
            fixture.write_report(raw="")
            fixture.write_manifest()
            self.verify_rejected(fixture, "report is empty")
        with self.subTest("truncated XML"):
            fixture = self.fixture("truncated")
            fixture.write_report(raw="<TestRun><Results>")
            fixture.write_manifest()
            self.verify_rejected(fixture, "report is corrupt")
        with self.subTest("wrong root element"):
            fixture = self.fixture("wrong-root")
            fixture.write_report(raw='<?xml version="1.0"?><NotTestRun />')
            fixture.write_manifest()
            self.verify_rejected(fixture, "not a TRX TestRun")
        with self.subTest("inconsistent counters"):
            fixture = self.fixture("bad-counters")
            fixture.write_report()
            path = fixture.root / "results.trx"
            broken = path.read_text(encoding="utf-8").replace('total="2"', 'total="3"')
            fixture.write_report(raw=broken)
            fixture.write_manifest()
            self.verify_rejected(fixture, "total counter")
        with self.subTest("corrupt manifest"):
            fixture = self.fixture("bad-manifest")
            fixture.write_report()
            fixture.write_manifest()
            fixture.manifest_path.write_text("{broken", encoding="utf-8")
            self.verify_rejected(fixture, "manifest is missing or corrupt")

    def test_failed_test_is_rejected(self):
        fixture = self.fixture()
        fixture.write_report(
            cases=[{"name": A, "outcome": "Passed"}, {"name": B, "outcome": "Failed"}]
        )
        fixture.write_manifest()
        self.verify_rejected(fixture, "failed test")

    def test_unexpected_skip_is_rejected(self):
        fixture = self.fixture()
        fixture.write_report(
            cases=[{"name": A, "outcome": "Passed"}, {"name": B, "outcome": "NotExecuted"}]
        )
        fixture.write_manifest()
        self.verify_rejected(fixture, "unexpected skipped test")

    def test_shared42_skip_requires_explicit_basis(self):
        fixture = self.fixture("no-basis", tests=(A, SHARED42))
        fixture.write_report(
            cases=[
                {"name": A, "outcome": "Passed"},
                {"name": SHARED42, "outcome": "NotExecuted"},
            ]
        )
        fixture.write_manifest()
        self.verify_rejected(fixture, "Shared42 cross-service test was skipped")

        waived = [
            {
                "test_name": SHARED42,
                "reason": "Environment-gated Shared42 cross-service probe",
                "basis": "waived",
                "waiver": "explicit synthetic waiver",
            }
        ]
        fixture.write_manifest(allowed_skips=waived)
        summary = fixture.verify()
        self.assertEqual(1, summary["skipped"])

        fixture.write_manifest(allowed_skips=waived, shared42_enabled=True)
        self.verify_rejected(fixture, "Shared42 dedicated probe is enabled")

        omitted = self.fixture("omitted", tests=(A, SHARED42))
        omitted.write_report(cases=[{"name": A, "outcome": "Passed"}])
        omitted.write_manifest(allowed_skips=waived)
        self.verify_rejected(omitted, "1 missing")

    def test_allowed_skip_requires_dedicated_verification_evidence(self):
        fixture = self.fixture("dedicated", tests=(A, SHARED42))
        fixture.write_report(
            cases=[
                {"name": A, "outcome": "Passed"},
                {"name": SHARED42, "outcome": "NotExecuted"},
            ]
        )
        dedicated = [
            {
                "test_name": SHARED42,
                "reason": "Environment-gated Shared42 cross-service probe",
                "basis": "dedicated-verification",
                "evidence": "shared42-probe-result.json",
            }
        ]
        fixture.write_manifest(allowed_skips=dedicated)
        self.verify_rejected(fixture, "no dedicated verification evidence")

        receipt = {
            "schema_version": 1,
            "status": "passed",
            "test_name": SHARED42,
            "commit": COMMIT,
            "test_assembly": {
                "path": str(fixture.assembly),
                "sha256": sha256_file(fixture.assembly),
            },
            "run_id": str(uuid.uuid4()),
            "trx_sha256": "c" * 64,
            "verified_at": fixture.now.isoformat(),
        }
        receipt_path = fixture.root / "shared42-probe-result.json"
        receipt_path.write_text(json.dumps(receipt), encoding="utf-8")
        summary = fixture.verify()
        self.assertEqual(1, summary["skipped"])
        self.assertEqual(1, summary["passed"])

        receipt["commit"] = OTHER_COMMIT
        receipt_path.write_text(json.dumps(receipt), encoding="utf-8")
        self.verify_rejected(fixture, "different commit")

    def test_old_build_or_commit_masquerade_is_rejected(self):
        with self.subTest("commit mismatch"):
            fixture = self.fixture("commit")
            fixture.write_report()
            fixture.write_manifest(commit=OTHER_COMMIT)
            self.verify_rejected(fixture, "belongs to commit")
        with self.subTest("old report timestamps"):
            fixture = self.fixture("stale")
            fixture.write_report(
                start=fixture.now - dt.timedelta(seconds=120),
                finish=fixture.now - dt.timedelta(seconds=100),
            )
            fixture.write_manifest()
            self.verify_rejected(fixture, "timestamps are outside")
        with self.subTest("old assembly path"):
            fixture = self.fixture("path")
            fixture.write_report(
                code_base=str(
                    fixture.root / "old-bin" / "Ruoyu.Study.Student.Domain.Tests.dll"
                )
            )
            fixture.write_manifest()
            self.verify_rejected(fixture, "different test assembly")
        with self.subTest("changed assembly digest"):
            fixture = self.fixture("digest")
            fixture.write_report()
            fixture.write_manifest()
            fixture.assembly.write_bytes(b"rebuilt-different-assembly")
            self.verify_rejected(fixture, "assembly digest")
        with self.subTest("report changed after manifest"):
            fixture = self.fixture("tampered")
            fixture.write_report()
            fixture.write_manifest()
            (fixture.root / "results.trx").write_text(
                (fixture.root / "results.trx").read_text(encoding="utf-8") + " ",
                encoding="utf-8",
            )
            self.verify_rejected(fixture, "modified after manifest creation")
        with self.subTest("report run id mismatch"):
            fixture = self.fixture("run-id")
            fixture.write_report()
            manifest = fixture.write_manifest()
            manifest["environments"][0]["shards"][0]["run_id"] = str(uuid.uuid4())
            fixture.manifest_path.write_text(json.dumps(manifest), encoding="utf-8")
            self.verify_rejected(fixture, "report run id does not match")

    def test_new_test_is_automatically_included_and_omission_is_rejected(self):
        fixture = self.fixture("new-test", tests=(A, B, C))
        fixture.write_report(cases=[{"name": A}, {"name": B}])
        fixture.write_manifest()
        self.verify_rejected(fixture, "1 missing")
        fixture.write_report(cases=[{"name": A}, {"name": B}, {"name": C}])
        fixture.write_manifest()
        self.assertEqual(3, fixture.verify()["total"])

    def test_parameterized_cases_with_identical_truncated_names_are_not_duplicates(self):
        truncated = chr(0x00B7) * 3
        parameterized = (
            "Ruoyu.Study.Student.Domain.Tests.TextbookAudioHttpTests."
            "MalformedUpstreamDataFailsSafelyAsync(path: \"/api/textbook-audio/documents\", "
            "data: \"{\\\"items\\\":[{\\\"id\\\":\\\"2222222222222222" + truncated + ")"
        )
        fixture = self.fixture("parameterized", tests=[parameterized] * 4)
        cases = [
            {"name": parameterized, "test_id": str(uuid.uuid4())}
            for _ in range(4)
        ]
        fixture.write_report(cases=cases)
        fixture.write_manifest()
        summary = fixture.verify()
        self.assertEqual(4, summary["total"])
        self.assertEqual(4, summary["passed"])

        duplicate_cases = [dict(case) for case in cases]
        duplicate_cases[3]["test_id"] = duplicate_cases[0]["test_id"]
        fixture.write_report(cases=duplicate_cases)
        fixture.write_manifest()
        self.verify_rejected(fixture, "duplicate test")

    def test_multi_environment_repeated_execution_requires_explicit_declaration(self):
        fixture = self.fixture("multi-env")
        linux = fixture.write_report("linux/results.trx", cases=[{"name": A}, {"name": B}])
        windows = fixture.write_report("windows/results.trx", cases=[{"name": A}, {"name": B}])
        environments = [
            {"name": "linux", "shards": [fixture.shard("linux/results.trx", 1, linux)]},
            {"name": "windows", "shards": [fixture.shard("windows/results.trx", 1, windows)]},
        ]
        fixture.write_manifest(environments=environments)
        summary = fixture.verify()
        self.assertEqual(2, summary["environment_count"])
        self.assertEqual(4, summary["total"])
        self.assertEqual(4, summary["passed"])

        duplicate_names = [
            {"name": "linux", "shards": environments[0]["shards"]},
            {"name": "linux", "shards": environments[1]["shards"]},
        ]
        fixture.write_manifest(environments=duplicate_names)
        self.verify_rejected(fixture, "duplicate environment declaration")

        same_environment = self.fixture("same-env")
        first = same_environment.write_report("same/shard-1.trx", cases=[{"name": A}, {"name": B}])
        second = same_environment.write_report("same/shard-2.trx", cases=[{"name": A}, {"name": B}])
        duplicated = [
            {
                "name": "default",
                "shards": [
                    same_environment.shard("same/shard-1.trx", 1, first),
                    same_environment.shard("same/shard-2.trx", 2, second),
                ],
            }
        ]
        same_environment.write_manifest(environments=duplicated, expected_shards=2)
        self.verify_rejected(same_environment, "duplicate test execution")

    def test_cli_exit_codes(self):
        fixture = self.fixture("cli")
        fixture.write_report()
        fixture.write_manifest()
        script = ROOT / "tests" / "verify_student_test_results.py"
        valid = subprocess.run(
            [sys.executable, str(script), str(fixture.manifest_path), "--expected-commit", COMMIT],
            capture_output=True,
            text=True,
        )
        self.assertEqual(0, valid.returncode, valid.stderr)
        self.assertIn("status=passed", valid.stdout)

        fixture.write_report(cases=[{"name": A}])
        fixture.write_manifest()
        invalid = subprocess.run(
            [sys.executable, str(script), str(fixture.manifest_path), "--expected-commit", COMMIT],
            capture_output=True,
            text=True,
        )
        self.assertEqual(1, invalid.returncode)
        self.assertIn("Student test verification failed", invalid.stderr)

    def test_discovery_parser_keeps_parameterized_entries_and_ignores_headers(self):
        text = (
            "Test run for synthetic.dll\n"
            "\u4ee5\u4e0b\u6d4b\u8bd5\u53ef\u7528:\n"
            "    Ns.Alpha.First\n"
            "    Ns.Alpha.Theory(x: \"a\")\n"
            "    Ns.Alpha.Theory(x: \"a\")\n"
            "\n"
        )
        self.assertEqual(
            ["Ns.Alpha.First", "Ns.Alpha.Theory(x: \"a\")", "Ns.Alpha.Theory(x: \"a\")"],
            runner.parse_discovered_tests(text),
        )
        self.assertEqual(
            [],
            runner.parse_discovered_tests("The following Tests are available:\n"),
        )


if __name__ == "__main__":
    unittest.main()
