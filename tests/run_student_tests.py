#!/usr/bin/env python3
"""Discover the Student suite, run it, and verify the TRX report against discovery and current build."""
from __future__ import annotations

import argparse
import datetime as dt
import hashlib
import json
import locale
import os
import subprocess
import sys
import uuid
import xml.etree.ElementTree as ET
from pathlib import Path

SCRIPT_DIR = Path(__file__).resolve().parent
ROOT = SCRIPT_DIR.parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))
import verify_student_test_results as verifier

PROJECT = "src/Tests/Ruoyu.Study.Student.Domain.Tests.csproj"
RESULTS_DIR = ROOT / "artifacts" / "student-test-results"
ALLOWED_SKIP = verifier.SHARED42_TEST


def utcnow():
    return dt.datetime.now(dt.timezone.utc)


def iso(moment):
    return moment.astimezone(dt.timezone.utc).isoformat()


def sha256_file(path):
    digest = hashlib.sha256()
    with Path(path).open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def decode_output(raw):
    for encoding in ("utf-8-sig", locale.getpreferredencoding(False), "utf-8"):
        try:
            return raw.decode(encoding)
        except (UnicodeDecodeError, LookupError):
            continue
    return raw.decode("utf-8", errors="replace")


def git_output(*arguments):
    result = subprocess.run(
        ["git", "-C", str(ROOT), *arguments],
        capture_output=True,
    )
    if result.returncode != 0:
        raise SystemExit("Unable to read git state; test verification requires a git checkout.")
    return decode_output(result.stdout).strip()


def report_run_id(path):
    try:
        root = ET.parse(path).getroot()
    except (ET.ParseError, OSError) as error:
        raise SystemExit("Student test report is corrupt or unreadable.") from error
    return root.get("id")


def parse_discovered_tests(text):
    tests = []
    for line in text.replace("\r\n", "\n").split("\n"):
        line = line.rstrip("\r")
        if line.startswith("    ") and line[4:].strip():
            tests.append(line[4:])
    return tests


def discover_tests(configuration, filter_expression=None):
    command = [
        "dotnet", "test", PROJECT, "--configuration", configuration,
        "--no-build", "--list-tests",
    ]
    if filter_expression:
        command += ["--filter", filter_expression]
    environment = dict(os.environ)
    environment["DOTNET_CLI_UI_LANGUAGE"] = "en"
    environment["VSLANG"] = "1033"
    result = subprocess.run(
        command, cwd=ROOT, env=environment, capture_output=True,
    )
    text = decode_output(result.stdout)
    if result.returncode != 0:
        raise SystemExit(
            "Student test discovery failed:\n" + text + decode_output(result.stderr)
        )
    tests = parse_discovered_tests(text)
    if not tests:
        raise SystemExit("Student test discovery produced no tests.")
    return tests


def find_assembly(configuration):
    config_directory = ROOT / "src" / "Tests" / "bin" / configuration
    candidates = sorted(
        config_directory.glob("net*/Ruoyu.Study.Student.Domain.Tests.dll")
    )
    if len(candidates) != 1:
        raise SystemExit(
            "Build the test project first: dotnet build src/Studia.sln --configuration "
            + configuration
        )
    return candidates[0].resolve()


def run_dotnet_tests(configuration, results_directory, report_name, filter_expression=None):
    command = [
        "dotnet", "test", PROJECT, "--configuration", configuration, "--no-build",
        "--logger", "trx;LogFileName=" + report_name,
        "--results-directory", str(results_directory),
    ]
    if filter_expression:
        command += ["--filter", filter_expression]
    return subprocess.run(command, cwd=ROOT).returncode


def run_verified_suite(
    configuration,
    *,
    results_directory,
    filter_expression=None,
    allowed_skips=None,
    environment_name="default",
    required_tests=None,
    receipt_path=None,
):
    """Discover, run and verify one test execution with provenance."""
    results_directory = Path(results_directory)
    started_at = utcnow()
    commit = git_output("rev-parse", "HEAD")
    worktree_clean = not bool(git_output("status", "--porcelain"))
    assembly = find_assembly(configuration)
    assembly_sha256 = sha256_file(assembly)

    tests = discover_tests(configuration, filter_expression)
    if required_tests is not None and tests != list(required_tests):
        raise SystemExit(
            "Student test discovery did not return the required dedicated tests; found "
            + repr(tests)
        )
    discovered = set(tests)
    allowed_skips = [
        item for item in list(allowed_skips or [])
        if item.get("test_name") in discovered
    ]

    results_directory.mkdir(parents=True, exist_ok=True)
    report_name = "results.trx"
    report_path = results_directory / report_name
    manifest_path = results_directory / "verification-manifest.json"
    for stale in (report_path, manifest_path):
        stale.unlink(missing_ok=True)

    test_returncode = run_dotnet_tests(
        configuration, results_directory, report_name, filter_expression
    )
    finished_at = utcnow()
    if not report_path.is_file():
        raise SystemExit("Student test report was not produced.")
    if sha256_file(assembly) != assembly_sha256:
        raise SystemExit(
            "The test assembly changed while tests were running; rebuild and rerun."
        )

    manifest = {
        "schema_version": 1,
        "run_id": str(uuid.uuid4()),
        "commit": commit,
        "worktree_clean": worktree_clean,
        "configuration": configuration,
        "test_project": PROJECT,
        "test_assembly": {"path": str(assembly), "sha256": assembly_sha256},
        "started_at": iso(started_at),
        "finished_at": iso(finished_at),
        "discovery": {
            "command": [
                "dotnet", "test", PROJECT, "--configuration", configuration,
                "--no-build", "--list-tests",
            ] + (["--filter", filter_expression] if filter_expression else []),
            "tests": tests,
            "count": len(tests),
        },
        "shared42": {"enabled": bool(os.environ.get("SHARED42_DIR"))},
        "expected_shards_per_environment": 1,
        "environments": [
            {
                "name": environment_name,
                "shards": [
                    {
                        "shard": 1,
                        "report": report_name,
                        "sha256": sha256_file(report_path),
                        "run_id": report_run_id(report_path),
                    }
                ],
            }
        ],
        "allowed_skips": allowed_skips,
    }
    manifest_path.write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )

    try:
        summary = verifier.verify_manifest(
            manifest_path, expected_commit=commit, verify_assembly=True
        )
    except verifier.InvalidReport as error:
        print(f"Student test verification failed: {error}", file=sys.stderr)
        return 1
    if test_returncode != 0:
        print(
            f"Student test command failed with exit code {test_returncode}.",
            file=sys.stderr,
        )
        return 1

    if receipt_path is not None:
        receipt_file = Path(receipt_path)
        receipt_file.parent.mkdir(parents=True, exist_ok=True)
        receipt = {
            "schema_version": 1,
            "status": "passed",
            "test_name": required_tests[0] if required_tests else ALLOWED_SKIP,
            "commit": commit,
            "test_assembly": {"path": str(assembly), "sha256": assembly_sha256},
            "run_id": manifest["run_id"],
            "trx_sha256": sha256_file(report_path),
            "verified_at": iso(utcnow()),
        }
        receipt_file.write_text(
            json.dumps(receipt, ensure_ascii=False, indent=2) + "\n",
            encoding="utf-8",
        )

    print(
        f"Verified {summary['total']} Student test results "
        f"({summary['passed']} passed, {summary['skipped']} skipped); "
        f"report: {report_path}; manifest: {manifest_path}."
    )
    return 0


def main(argv=None):
    parser = argparse.ArgumentParser(
        description="Run and verify the complete Student test suite."
    )
    parser.add_argument(
        "configuration", nargs="?", default="Release",
        help="Build configuration (default: Release)",
    )
    parser.add_argument(
        "--allow-shared42-skip", action="store_true",
        help="explicitly waive the external Shared42 dedicated probe when SHARED42_DIR is not set",
    )
    parser.add_argument(
        "--shared42-evidence", metavar="RECEIPT",
        help="receipt produced by tests/run_shared42_probe.py",
    )
    arguments = parser.parse_args(argv)
    shared42_enabled = bool(os.environ.get("SHARED42_DIR"))
    if shared42_enabled and (arguments.allow_shared42_skip or arguments.shared42_evidence):
        print(
            "SHARED42_DIR is set; Shared42 is executed, so do not pass "
            "--allow-shared42-skip or --shared42-evidence.",
            file=sys.stderr,
        )
        return 2

    allowed_skips = []
    if not shared42_enabled:
        if arguments.shared42_evidence:
            allowed_skips.append(
                {
                    "test_name": ALLOWED_SKIP,
                    "reason": "Environment-gated Shared42 cross-service probe; dedicated probe receipt supplied.",
                    "basis": "dedicated-verification",
                    "evidence": str(Path(arguments.shared42_evidence).resolve()),
                }
            )
        elif arguments.allow_shared42_skip:
            allowed_skips.append(
                {
                    "test_name": ALLOWED_SKIP,
                    "reason": "Environment-gated Shared42 cross-service probe; CI has no Portal/AI Tutor peers.",
                    "basis": "waived",
                    "waiver": "Explicit --allow-shared42-skip waiver; run tests/run_shared42_probe.py when peers are available.",
                }
            )
    return run_verified_suite(
        arguments.configuration,
        results_directory=RESULTS_DIR,
        allowed_skips=allowed_skips,
        environment_name="default",
    )


if __name__ == "__main__":
    raise SystemExit(main())
