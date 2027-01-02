#!/usr/bin/env python3
"""Verify Student test TRX reports against independent discovery and run provenance."""
from __future__ import annotations

import argparse
import collections
import datetime as dt
import hashlib
import json
import os
import re
import subprocess
import sys
import uuid
import xml.etree.ElementTree as ET
from pathlib import Path

NS = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"
SHARED42_TEST = (
    "Ruoyu.Study.Student.Domain.Tests.Shared42IntegratedProbeStudent."
    "EmendaAndChatsShareOriginalWithoutUploadIntake"
)
SHA1_PATTERN = re.compile(r"^[0-9a-f]{40}$")
SHA256_PATTERN = re.compile(r"^[0-9a-f]{64}$")
_FRACTION = re.compile(r"(\.\d{6})\d+")


class InvalidReport(Exception):
    """The verification manifest, report, or result set is not trustworthy."""


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with Path(path).open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _parse_timestamp(value, label: str) -> dt.datetime:
    if not isinstance(value, str) or not value.strip():
        raise InvalidReport(f"missing timestamp: {label}")
    text = value.strip()
    if text.endswith("Z"):
        text = text[:-1] + "+00:00"
    text = _FRACTION.sub(r"\1", text)
    try:
        parsed = dt.datetime.fromisoformat(text)
    except ValueError as error:
        raise InvalidReport(f"invalid timestamp for {label}") from error
    if parsed.tzinfo is None:
        raise InvalidReport(f"timestamp for {label} has no timezone")
    return parsed.astimezone(dt.timezone.utc)


def _require_guid(value, label: str) -> str:
    if not isinstance(value, str):
        raise InvalidReport(f"missing {label}")
    try:
        uuid.UUID(value)
    except ValueError as error:
        raise InvalidReport(f"invalid {label}") from error
    return value


def _normalized_path(value: str) -> str:
    return os.path.normcase(os.path.realpath(os.path.abspath(value)))


def _read_xml(path: Path):
    try:
        data = path.read_bytes()
    except OSError as error:
        raise InvalidReport(f"report is missing or unreadable: {path.name}") from error
    if not data.strip():
        raise InvalidReport("report is empty")
    try:
        return ET.fromstring(data)
    except ET.ParseError as error:
        raise InvalidReport(f"report is corrupt: {error}") from error


def read_trx(path, *, expected_code_base=None):
    """Parse one VSTest TRX report and validate its internal structure."""
    path = Path(path)
    root = _read_xml(path)
    if root.tag != f"{{{NS}}}TestRun":
        raise InvalidReport("report root element is not a TRX TestRun")
    run_id = _require_guid(root.get("id"), "report run id")

    times = root.find(f"{{{NS}}}Times")
    if times is None:
        raise InvalidReport("report has no run times")
    creation = _parse_timestamp(times.get("creation"), "report creation")
    queued = _parse_timestamp(times.get("queuing"), "report queuing")
    start = _parse_timestamp(times.get("start"), "report start")
    finish = _parse_timestamp(times.get("finish"), "report finish")
    if finish < start:
        raise InvalidReport("report finish time precedes its start time")

    results_element = root.find(f"{{{NS}}}Results")
    definitions_element = root.find(f"{{{NS}}}TestDefinitions")
    entries_element = root.find(f"{{{NS}}}TestEntries")
    summary_element = root.find(f"{{{NS}}}ResultSummary")
    if (
        results_element is None
        or definitions_element is None
        or entries_element is None
        or summary_element is None
    ):
        raise InvalidReport("report is incomplete")

    expected_code_base_normalized = (
        _normalized_path(str(expected_code_base)) if expected_code_base is not None else None
    )

    definitions = {}
    for definition in definitions_element.findall(f"{{{NS}}}UnitTest"):
        definition_id = _require_guid(definition.get("id"), "definition id")
        if definition_id in definitions:
            raise InvalidReport("report contains duplicate test definitions")
        definition_name = definition.get("name")
        if not isinstance(definition_name, str) or not definition_name:
            raise InvalidReport("test definition has no name")
        method = definition.find(f"{{{NS}}}TestMethod")
        if method is None:
            raise InvalidReport(f"test definition has no TestMethod: {definition_name}")
        code_base = method.get("codeBase")
        class_name = method.get("className")
        method_name = method.get("name")
        if not code_base or not class_name or not method_name:
            raise InvalidReport(f"test definition is incomplete: {definition_name}")
        if (
            expected_code_base_normalized is not None
            and _normalized_path(code_base) != expected_code_base_normalized
        ):
            raise InvalidReport(f"report was produced by a different test assembly: {code_base}")
        definitions[definition_id] = {
            "name": definition_name,
            "code_base": code_base,
            "class_name": class_name,
            "method_name": method_name,
        }

    result_nodes = results_element.findall(f"{{{NS}}}UnitTestResult")
    if not result_nodes:
        raise InvalidReport("report contains no test results")

    results = []
    outcomes = collections.Counter()
    seen_test_ids = set()
    seen_execution_ids = set()
    for node in result_nodes:
        test_id = _require_guid(node.get("testId"), "result test id")
        test_name = node.get("testName")
        outcome = node.get("outcome")
        if not isinstance(test_name, str) or not test_name:
            raise InvalidReport("result has no test name")
        if not isinstance(outcome, str) or not outcome:
            raise InvalidReport(f"result has no outcome: {test_name}")
        if test_id in seen_test_ids:
            raise InvalidReport(f"duplicate test result in report: {test_name}")
        seen_test_ids.add(test_id)
        definition = definitions.get(test_id)
        if definition is None:
            raise InvalidReport(f"result has no matching test definition: {test_name}")
        if definition["name"] != test_name:
            raise InvalidReport(f"result name does not match its definition: {test_name}")
        execution_id = node.get("executionId")
        if execution_id is not None:
            _require_guid(execution_id, "result execution id")
            if execution_id in seen_execution_ids:
                raise InvalidReport(f"duplicate execution id in report: {test_name}")
            seen_execution_ids.add(execution_id)
        outcomes[outcome] += 1
        results.append(
            {
                "test_id": test_id,
                "execution_id": execution_id,
                "name": test_name,
                "outcome": outcome,
                "definition": definition,
            }
        )

    if set(definitions) != seen_test_ids:
        raise InvalidReport("report test definitions and results do not match")

    entries = entries_element.findall(f"{{{NS}}}TestEntry")
    if len(entries) != len(results):
        raise InvalidReport("report test entries do not match results")
    entry_ids = set()
    for entry in entries:
        entry_test_id = _require_guid(entry.get("testId"), "entry test id")
        if entry_test_id in entry_ids or entry_test_id not in seen_test_ids:
            raise InvalidReport("report test entries are inconsistent")
        entry_ids.add(entry_test_id)

    summary_outcome = summary_element.get("outcome")
    counters_element = summary_element.find(f"{{{NS}}}Counters")
    if counters_element is None:
        raise InvalidReport("report has no result counters")

    def counter(name: str) -> int:
        raw = counters_element.get(name)
        if raw is None or not raw.isdigit():
            raise InvalidReport(f"report counter is invalid: {name}")
        return int(raw)

    total = counter("total")
    executed = counter("executed")
    passed = counter("passed")
    failed = counter("failed")
    actual_passed = outcomes["Passed"]
    actual_failed = outcomes["Failed"]
    if total != len(results):
        raise InvalidReport("report total counter does not match its results")
    if passed != actual_passed or failed != actual_failed:
        raise InvalidReport("report pass/fail counters do not match its results")
    if executed != actual_passed + actual_failed:
        raise InvalidReport("report executed counter does not match its results")
    if actual_failed > 0:
        if summary_outcome != "Failed":
            raise InvalidReport("report summary does not reflect its failed results")
    elif summary_outcome != "Completed":
        raise InvalidReport(f"report summary outcome is not Completed: {summary_outcome}")

    return {
        "path": path,
        "run_id": run_id,
        "creation": creation,
        "queued": queued,
        "start": start,
        "finish": finish,
        "results": results,
        "outcomes": outcomes,
        "total": total,
        "passed": actual_passed,
        "failed": actual_failed,
        "skipped": outcomes["NotExecuted"],
    }


def _verify_dedicated_evidence(
    evidence, manifest_directory: Path, commit: str, assembly_sha256: str, test_name: str
):
    if not isinstance(evidence, str) or not evidence.strip():
        raise InvalidReport(f"allowed skipped test {test_name} requires dedicated verification evidence")
    path = Path(evidence)
    if not path.is_absolute():
        path = manifest_directory / path
    if not path.is_file():
        raise InvalidReport(
            f"allowed skipped test {test_name} has no dedicated verification evidence; "
            "the dedicated run was not executed or its receipt is missing"
        )
    try:
        data = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as error:
        raise InvalidReport("dedicated verification evidence is corrupt or unreadable") from error
    if not isinstance(data, dict) or data.get("schema_version") != 1:
        raise InvalidReport("dedicated verification evidence has an unsupported format")
    if data.get("status") != "passed":
        raise InvalidReport("dedicated verification did not pass")
    if data.get("test_name") != test_name:
        raise InvalidReport("dedicated verification evidence names a different test")
    if data.get("commit") != commit:
        raise InvalidReport("dedicated verification evidence belongs to a different commit")
    evidence_assembly = data.get("test_assembly")
    if (
        not isinstance(evidence_assembly, dict)
        or evidence_assembly.get("sha256") != assembly_sha256
    ):
        raise InvalidReport("dedicated verification evidence belongs to a different test assembly")
    if not isinstance(data.get("trx_sha256"), str) or not SHA256_PATTERN.match(data["trx_sha256"]):
        raise InvalidReport("dedicated verification evidence has no valid report digest")
    if not isinstance(data.get("run_id"), str) or not data["run_id"]:
        raise InvalidReport("dedicated verification evidence has no run id")
    return data


def verify_manifest(manifest_path, *, expected_commit=None, verify_assembly=True):
    """Verify all declared environments and shards against independent discovery and current build."""
    manifest_path = Path(manifest_path)
    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as error:
        raise InvalidReport("verification manifest is missing or corrupt") from error
    if not isinstance(manifest, dict) or manifest.get("schema_version") != 1:
        raise InvalidReport("verification manifest has an unsupported format")
    manifest_directory = manifest_path.resolve().parent

    run_id = _require_guid(manifest.get("run_id"), "manifest run id")
    commit = manifest.get("commit")
    if not isinstance(commit, str) or not SHA1_PATTERN.match(commit):
        raise InvalidReport("verification manifest has no valid git commit")
    if expected_commit is not None:
        expected_commit = str(expected_commit).strip().lower()
        if not SHA1_PATTERN.match(expected_commit):
            raise InvalidReport("expected git commit is invalid")
        if commit != expected_commit:
            raise InvalidReport(
                f"verification manifest belongs to commit {commit[:12]}, expected {expected_commit[:12]}"
            )

    started_at = _parse_timestamp(manifest.get("started_at"), "manifest start")
    finished_at = _parse_timestamp(manifest.get("finished_at"), "manifest finish")
    if finished_at < started_at:
        raise InvalidReport("verification manifest finish time precedes its start time")

    test_assembly = manifest.get("test_assembly")
    if not isinstance(test_assembly, dict):
        raise InvalidReport("verification manifest has no test assembly identity")
    assembly_path = test_assembly.get("path")
    assembly_sha256 = test_assembly.get("sha256")
    if not isinstance(assembly_path, str) or not assembly_path:
        raise InvalidReport("verification manifest has no test assembly path")
    if not isinstance(assembly_sha256, str) or not SHA256_PATTERN.match(assembly_sha256):
        raise InvalidReport("verification manifest has no valid test assembly digest")
    assembly_file = Path(assembly_path)
    if not assembly_file.is_absolute():
        assembly_file = manifest_directory / assembly_file
    if verify_assembly:
        try:
            actual_sha256 = sha256_file(assembly_file)
        except OSError as error:
            raise InvalidReport(
                "test assembly is missing or unreadable; build the tested revision first"
            ) from error
        if actual_sha256 != assembly_sha256:
            raise InvalidReport(
                "test assembly digest does not match the verification manifest; "
                "the report belongs to a different build artifact"
            )

    discovery = manifest.get("discovery")
    if not isinstance(discovery, dict):
        raise InvalidReport("verification manifest has no discovery inventory")
    tests = discovery.get("tests")
    count = discovery.get("count")
    if (
        not isinstance(tests, list)
        or not tests
        or any(not isinstance(item, str) or not item for item in tests)
    ):
        raise InvalidReport("test discovery inventory is empty or invalid")
    if isinstance(count, bool) or not isinstance(count, int) or count != len(tests):
        raise InvalidReport("test discovery count does not match its inventory")
    expected_counts = collections.Counter(tests)
    expected_total = len(tests)

    shared42 = manifest.get("shared42", {})
    if not isinstance(shared42, dict):
        raise InvalidReport("verification manifest has an invalid Shared42 configuration")
    shared42_enabled = bool(shared42.get("enabled", False))

    allowed_skips = manifest.get("allowed_skips", [])
    if not isinstance(allowed_skips, list):
        raise InvalidReport("verification manifest has an invalid allowed skip list")
    allowed_by_name = {}
    for item in allowed_skips:
        if not isinstance(item, dict):
            raise InvalidReport("allowed skip entry is invalid")
        name = item.get("test_name")
        reason = item.get("reason")
        basis = item.get("basis")
        if not isinstance(name, str) or name not in expected_counts:
            raise InvalidReport("allowed skip is not part of the discovered test inventory")
        if name != SHARED42_TEST:
            raise InvalidReport(
                "only the environment-gated Shared42 test may be declared as an allowed skip"
            )
        if name in allowed_by_name:
            raise InvalidReport(f"duplicate allowed skip declaration: {name}")
        if not isinstance(reason, str) or not reason.strip():
            raise InvalidReport("allowed skip has no reason")
        if basis == "waived":
            if not isinstance(item.get("waiver"), str) or not item["waiver"].strip():
                raise InvalidReport("waived skip has no explicit waiver")
        elif basis == "dedicated-verification":
            if not isinstance(item.get("evidence"), str) or not item["evidence"].strip():
                raise InvalidReport("dedicated-verification skip has no evidence path")
        else:
            raise InvalidReport("allowed skip has an unknown basis")
        if name == SHARED42_TEST and shared42_enabled:
            raise InvalidReport(
                "Shared42 dedicated probe is enabled; a skipped result is not allowed"
            )
        allowed_by_name[name] = item

    environments = manifest.get("environments")
    expected_shards = manifest.get("expected_shards_per_environment")
    if isinstance(expected_shards, bool) or not isinstance(expected_shards, int) or expected_shards < 1:
        raise InvalidReport("verification manifest has an invalid expected shard count")
    if not isinstance(environments, list) or not environments:
        raise InvalidReport("verification manifest has no declared environments")

    tolerance = dt.timedelta(seconds=5)
    seen_env_names = set()
    env_summaries = []
    aggregate_total = 0
    aggregate_passed = 0
    aggregate_skipped = 0
    for environment in environments:
        if not isinstance(environment, dict):
            raise InvalidReport("environment declaration is invalid")
        env_name = environment.get("name")
        if not isinstance(env_name, str) or not env_name.strip():
            raise InvalidReport("environment declaration has no name")
        if env_name in seen_env_names:
            raise InvalidReport(f"duplicate environment declaration: {env_name}")
        seen_env_names.add(env_name)
        shards = environment.get("shards")
        if not isinstance(shards, list) or len(shards) != expected_shards:
            found = len(shards) if isinstance(shards, list) else 0
            raise InvalidReport(
                f"environment {env_name}: expected {expected_shards} shard report(s), found {found}"
            )
        seen_shards = set()
        seen_report_paths = set()
        test_ids = set()
        name_counts = collections.Counter()
        env_results = []
        for shard in shards:
            if not isinstance(shard, dict):
                raise InvalidReport(f"environment {env_name}: shard declaration is invalid")
            number = shard.get("shard")
            if (
                isinstance(number, bool)
                or not isinstance(number, int)
                or number < 1
                or number > expected_shards
            ):
                raise InvalidReport(f"environment {env_name}: invalid shard number")
            if number in seen_shards:
                raise InvalidReport(f"environment {env_name}: duplicate shard {number}")
            seen_shards.add(number)
            relative_report = shard.get("report")
            if not isinstance(relative_report, str) or not relative_report.strip():
                raise InvalidReport(f"environment {env_name} shard {number}: missing report path")
            report_path = Path(relative_report)
            if not report_path.is_absolute():
                report_path = manifest_directory / report_path
            report_key = _normalized_path(str(report_path))
            if report_key in seen_report_paths:
                raise InvalidReport(
                    f"environment {env_name}: report file is reused by multiple shards"
                )
            seen_report_paths.add(report_key)
            if not report_path.is_file():
                raise InvalidReport(
                    f"environment {env_name} shard {number}: report is missing (missing shard)"
                )
            declared_sha = shard.get("sha256")
            if not isinstance(declared_sha, str) or not SHA256_PATTERN.match(declared_sha):
                raise InvalidReport(
                    f"environment {env_name} shard {number}: report digest is missing"
                )
            if sha256_file(report_path) != declared_sha:
                raise InvalidReport(
                    f"environment {env_name} shard {number}: report was modified after manifest creation"
                )
            report = read_trx(report_path, expected_code_base=assembly_file)
            declared_run_id = _require_guid(
                shard.get("run_id"), f"environment {env_name} shard {number} report run id"
            )
            if declared_run_id != report["run_id"]:
                raise InvalidReport(
                    f"environment {env_name} shard {number}: report run id does not match the verification manifest"
                )
            if report["start"] < started_at - tolerance or report["finish"] > finished_at + tolerance:
                raise InvalidReport(
                    f"environment {env_name} shard {number}: report timestamps are outside the "
                    "current verification run (stale or old-build report)"
                )
            for result in report["results"]:
                test_id = result["test_id"]
                if test_id in test_ids:
                    raise InvalidReport(
                        f"environment {env_name}: duplicate test execution in reports: {result['name']}"
                    )
                test_ids.add(test_id)
                name_counts[result["name"]] += 1
                env_results.append(result)
        if seen_shards != set(range(1, expected_shards + 1)):
            raise InvalidReport(f"environment {env_name}: shard reports are incomplete")

        passed = 0
        skipped = 0
        for result in env_results:
            outcome = result["outcome"]
            name = result["name"]
            if outcome == "Passed":
                passed += 1
            elif outcome == "NotExecuted":
                allowed = allowed_by_name.get(name)
                if allowed is None:
                    if name == SHARED42_TEST:
                        raise InvalidReport(
                            "Shared42 cross-service test was skipped without dedicated verification "
                            "evidence or an explicit --allow-shared42-skip waiver"
                        )
                    raise InvalidReport(f"environment {env_name}: unexpected skipped test: {name}")
                if allowed["basis"] == "dedicated-verification":
                    _verify_dedicated_evidence(
                        allowed["evidence"], manifest_directory, commit, assembly_sha256, name
                    )
                skipped += 1
            elif outcome == "Failed":
                raise InvalidReport(f"environment {env_name}: failed test: {name}")
            else:
                raise InvalidReport(
                    f"environment {env_name}: unexpected test outcome for {name}: {outcome}"
                )

        missing = expected_counts - name_counts
        unexpected = name_counts - expected_counts
        if missing or unexpected:
            details = []
            if missing:
                details.append(f"{sum(missing.values())} missing")
            if unexpected:
                details.append(f"{sum(unexpected.values())} unexpected or duplicate")
            example = next(iter(missing or unexpected))
            raise InvalidReport(
                f"environment {env_name}: test results do not match the discovered inventory "
                f"({', '.join(details)}), for example {example}"
            )
        if len(env_results) != expected_total:
            raise InvalidReport(
                f"environment {env_name}: result total does not match the discovered total"
            )
        if passed == 0:
            raise InvalidReport(f"environment {env_name}: no tests were executed and passed")
        env_summaries.append(
            {
                "name": env_name,
                "shards": expected_shards,
                "total": len(env_results),
                "passed": passed,
                "skipped": skipped,
            }
        )
        aggregate_total += len(env_results)
        aggregate_passed += passed
        aggregate_skipped += skipped

    return {
        "run_id": run_id,
        "commit": commit,
        "environment_count": len(env_summaries),
        "shards": expected_shards,
        "expected": expected_total,
        "total": aggregate_total,
        "passed": aggregate_passed,
        "skipped": aggregate_skipped,
        "environments": env_summaries,
    }


def _git_head():
    try:
        result = subprocess.run(
            ["git", "rev-parse", "HEAD"],
            cwd=Path(__file__).resolve().parent.parent,
            capture_output=True,
            text=True,
            encoding="utf-8",
        )
    except OSError:
        return None
    return result.stdout.strip() if result.returncode == 0 else None


def main(argv=None):
    parser = argparse.ArgumentParser(
        description="Verify Student TRX reports against independent discovery and current build."
    )
    parser.add_argument("manifest", help="Path to verification-manifest.json")
    parser.add_argument("--expected-commit", help="Git commit expected for this verification")
    parser.add_argument(
        "--skip-assembly-check",
        action="store_true",
        help="Skip hashing the local test assembly (only for offline report audits)",
    )
    arguments = parser.parse_args(argv)
    try:
        expected_commit = arguments.expected_commit or _git_head()
        if not expected_commit:
            raise InvalidReport("expected git commit is required")
        summary = verify_manifest(
            arguments.manifest,
            expected_commit=expected_commit,
            verify_assembly=not arguments.skip_assembly_check,
        )
    except InvalidReport as error:
        print(f"Student test verification failed: {error}", file=sys.stderr)
        return 1
    print(
        f"Verified Student test results: commit={summary['commit']} "
        f"environments={summary['environment_count']} shards={summary['shards']} "
        f"expected_per_environment={summary['expected']} total={summary['total']} "
        f"passed={summary['passed']} skipped={summary['skipped']} status=passed"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
