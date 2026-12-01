#!/usr/bin/env python3
"""Run the entire Student suite and require a fresh, nonempty test report."""
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

PROJECT = "src/Tests/Ruoyu.Study.Student.Domain.Tests.csproj"


def main():
    configuration = sys.argv[1] if len(sys.argv) > 1 else "Release"
    with tempfile.TemporaryDirectory(prefix="student-test-results-") as results:
        subprocess.run(["dotnet", "test", PROJECT, "--configuration", configuration, "--no-build",
                        "--logger", "trx;LogFileName=results.trx", "--results-directory", results], check=True)
        root = ET.parse(Path(results) / "results.trx").getroot()
        records = root.findall("./{*}Results/{*}UnitTestResult")
        if not any(record.get("outcome") == "Passed" for record in records):
            sys.exit("Student produced no passed tests.")
        print(f"Verified {len(records)} Student test results.")


if __name__ == "__main__":
    main()
