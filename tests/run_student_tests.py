#!/usr/bin/env python3
"""Run the entire Student suite, verify every result, and keep the TRX report."""
import os
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

PROJECT = "src/Tests/Ruoyu.Study.Student.Domain.Tests.csproj"
RESULTS_DIR = Path(__file__).resolve().parent.parent / "artifacts" / "student-test-results"
ALLOWED_SKIP = (
    "Ruoyu.Study.Student.Domain.Tests.Shared42IntegratedProbeStudent."
    "EmendaAndChatsShareOriginalWithoutUploadIntake"
)


def verify_results(report, shared42_enabled):
    """Allow only the environment-gated Shared42 skip; every other result must pass."""
    root = ET.parse(report).getroot()
    records = root.findall("./{*}Results/{*}UnitTestResult")
    if not records:
        raise SystemExit("Student produced no test results.")
    passed = 0
    skipped = 0
    for record in records:
        outcome = record.get("outcome")
        name = record.get("testName")
        if outcome == "Passed":
            passed += 1
        elif outcome == "NotExecuted" and name == ALLOWED_SKIP and not shared42_enabled:
            skipped += 1
        else:
            raise SystemExit(f"Unexpected Student test result: {name} ({outcome}).")
    if passed == 0:
        raise SystemExit("Student produced no passed tests.")
    if skipped > 1:
        raise SystemExit(f"Duplicate skipped result for {ALLOWED_SKIP}.")
    return len(records), passed, skipped


def main():
    configuration = sys.argv[1] if len(sys.argv) > 1 else "Release"
    RESULTS_DIR.mkdir(parents=True, exist_ok=True)
    report = RESULTS_DIR / "results.trx"
    report.unlink(missing_ok=True)
    subprocess.run([
        "dotnet", "test", PROJECT, "--configuration", configuration, "--no-build",
        "--logger", "trx;LogFileName=" + report.name,
        "--results-directory", str(RESULTS_DIR),
    ], check=True)
    if not report.is_file():
        raise SystemExit("Student test report was not produced.")
    total, passed, skipped = verify_results(report, bool(os.environ.get("SHARED42_DIR")))
    print(f"Verified {total} Student test results ({passed} passed, {skipped} skipped); report: {report}.")


if __name__ == "__main__":
    main()
