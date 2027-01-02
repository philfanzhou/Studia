#!/usr/bin/env python3
"""Run Studia's side of the Shared42 cross-service probe when the coordinator environment is present."""
from __future__ import annotations

import os
import sys
from pathlib import Path

SCRIPT_DIR = Path(__file__).resolve().parent
ROOT = SCRIPT_DIR.parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))
import run_student_tests as suite

REQUIRED_ENVIRONMENT = ("SHARED42_DIR", "SHARED42_STUDENT", "SHARED42_PORTAL_KEY")
RESULTS_DIR = ROOT / "artifacts" / "shared42-test-results"
RECEIPT_PATH = RESULTS_DIR / "shared42-probe-result.json"


def main(argv=None):
    configuration = argv[0] if argv else "Release"
    missing = [name for name in REQUIRED_ENVIRONMENT if not os.environ.get(name)]
    if missing:
        print(
            "Shared42 probe prerequisites are missing: "
            + ", ".join(missing)
            + ". This dedicated entry requires the external Portal and AI Tutor "
            "coordinator; nothing was executed.",
            file=sys.stderr,
        )
        return 2
    coordinator_directory = Path(os.environ["SHARED42_DIR"])
    if not coordinator_directory.is_dir():
        print(
            f"SHARED42_DIR is not a directory: {coordinator_directory}. Nothing was executed.",
            file=sys.stderr,
        )
        return 2
    return suite.run_verified_suite(
        configuration,
        results_directory=RESULTS_DIR,
        filter_expression="FullyQualifiedName~Shared42IntegratedProbeStudent",
        allowed_skips=[],
        environment_name="shared42",
        required_tests=[suite.ALLOWED_SKIP],
        receipt_path=RECEIPT_PATH,
    )


if __name__ == "__main__":
    raise SystemExit(main())
