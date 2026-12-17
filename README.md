# Studia

Studia is a self-hosted learner service. It owns student profiles, account mappings, open subjects, learning images and listening records. Learning platforms call its internal HTTP API on port 5005. Studia integrates with Lexarbor and Doctheca and provides shared originals to authorized Emenda jobs.

## Agent access

Connect a native agent to `/mcp` on port 5005. A SignaCore administrator can issue and revoke scoped keys at `/admin`. See [agent access](docs/modules/AgentAccess.md) for the ten tools, permissions, network boundaries and report examples.

## Management system student search

Emenda's admin backend can call `GET /api/admin/integrations/student-directory/search?q=<name>&page=1` on the internal Studia origin. Set `STUDIA_ADMIN_DIRECTORY_EMENDA_API_KEY` when using start.sh (configuration key `AdminStudentDirectory:EmendaApiKey`). Provision a dedicated random token of 32–4096 printable ASCII characters without spaces on both backends and send it in `X-Studia-Admin-Api-Key`. Use HTTPS outside a trusted private network.

The endpoint accepts a trimmed name substring (1–100 characters). It returns `{ "success": true, "data": { "items": [{"id":"…","name":"…","grade":1}], "nextPage":null } }` with up to 20 profiles per page, ordered by name and ID. An empty result is a successful search. An unconfigured key yields 503, an invalid credential yields 401 and invalid input yields 400. Existing portal routes keep their current access contracts.

## Build and test

Use the .NET 10 SDK. Run these commands from the repository root.

```sh
dotnet build src/Studia.sln --configuration Release
# Set STUDENT_SCAN_TEST_CONNECTION to a disposable PostgreSQL 15 admin connection first.
python3 tests/run_student_tests.py Release
docker build -f src/Host/Dockerfile -t studia:local .
```

The test account creates and drops isolated databases. The source includes its shared libraries and test fixtures. Both Portals consume Studia over HTTP.

## Releases and deployment

Pushing a version tag such as `v1.2.3-rc.1` runs CI and publishes a GitHub release and a multi-platform image to `ghcr.io/philfanzhou/studia`. Image tags omit the leading v. Stable tags also update the stable aliases. Pin the released digest in `STUDIA_IMAGE` before running `bash start.sh`. Supply database and object storage settings through deployment configuration. The existing database, migrations, object locations and service identities carry over from Ruoyu.Study.

See [deployment](docs/development/Deployment.md), [service documentation](docs/README.md) and the [MIT license](LICENSE).

## Source provenance

Extracted from Ruoyu.Study commit `ee58b013057858e9e17b4073be5131fdecebc046`. The four projects under `src/Shared` and the two raster fixtures were imported from the same revision. Preserve the bundled third-party notice when distributing the image.
