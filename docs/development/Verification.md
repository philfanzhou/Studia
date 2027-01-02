# Verification

From the repository root, run `dotnet build src/Studia.sln -c Release`. Set `STUDENT_SCAN_TEST_CONNECTION` to a dedicated PostgreSQL 15 admin connection and run `python3 tests/run_student_tests.py Release`. The fixtures create isolated databases and drop them on completion. CI runs the full suite, verifies every result (allowing only the environment-gated Shared42 skip) and uploads the TRX report, checks deployment inputs and builds the container. The runtime readiness endpoint is `GET /health`.

## Shared42 cross-process check

Run the [platform probe](https://gitee.com/philfanzhou/Ruoyu.Study/tree/master/tests/integration/scripts/shared-originals) separately with the Release test DLL, a restored Portal test project and an AI Tutor checkout with dependencies installed. Use the managed tutoring version of both fixtures. The coordinator sets the temporary credentials, identifiers and rendezvous directory. Use a disposable PostgreSQL 15 cluster reachable only by local socket or loopback.

The probe checks two conversations and a follow-up against Studia's execution and image tables. The model stub sees the expected bytes while the stored questions retain MIME markers. A second upload of the same bytes conflicts. An explicit link grants one Emenda job access without creating an upload record or another file. The unrelated holder stays denied. This uses the real Studia endpoints with a synthetic job identity and does not start an Emenda worker.
