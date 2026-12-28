# Verification

From the repository root, run `dotnet build src/Studia.sln -c Release`. Set `STUDENT_SCAN_TEST_CONNECTION` to a dedicated PostgreSQL 15 admin connection and run `python3 tests/run_student_tests.py Release`. The fixtures create isolated databases and drop them on completion. CI runs the full suite, verifies every result (allowing only the environment-gated Shared42 skip) and uploads the TRX report, checks deployment inputs and builds the container. The runtime readiness endpoint is `GET /health`.
