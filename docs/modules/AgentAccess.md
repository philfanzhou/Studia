# Studia agent access

[Tutoring tools and HTTP routes](./Tutoring.md#analysis-readers) use separate cross-subject grants for transcripts and images. Neither grant allows access to [soft-deleted conversations](Tutoring.md#administrator-soft-deletion-and-recovery), including through a known execution ID or a cached image chunk.

Studia hosts stateless Streamable HTTP on `/mcp` using the existing port 5005. There is no separate process, port or enable setting. With an empty key registry no agent can connect. Agents contact each service separately. Studia does not forward agent credentials to Emenda, Lexarbor or other services.

## Administrator setup

Register a confidential SignaCore client for this Studia deployment. Use the authorization code flow with PKCE, scopes `openid profile`, a per-application audience and a signed ID token with `role=admin`. Register the exact callback, including the browser-facing port. Supply the following through protected deployment configuration. When running `start.sh`, export the four variables into its environment. The script forwards their names to Docker.

| Environment variable | Example or source |
|---|---|
| `Admin__Oidc__BrowserOrigin` | Optional trusted browser origin, without a trailing slash. Only affects authorize and logout. HTTP requires an HTTP callback on the same host. |
| `Admin__Oidc__Authority` | `https://identity.example.org` |
| `Admin__Oidc__ClientId` | The Studia client registered in SignaCore |
| `Admin__Oidc__ClientSecret` | The secret for this client |
| `Admin__Oidc__RedirectUri` | `https://studia.example.org/admin/auth/oidc/callback` |

Both URLs accept HTTP for trusted private networks. HTTP exposes credentials and records in transit. Use TLS at the network boundary. Only give external MCP clients a route to `/mcp`. Keep `/admin` and its subpaths on the administrator network. Never forward the entire 5005 listener to agents. Legacy internal APIs rely on trusted Portal authorization. Avoid logging Authorization headers, query strings, cookies, tool arguments or responses.

Open `/admin` to sign in. Missing or invalid settings leave the console unavailable (503) without disabling existing keys or the internal APIs. The admin cookie lasts 30 minutes and is scoped to `/admin`. Register the exact post-logout URI on the same origin as the callback, with path `/admin/auth/oidc/logout/return`. Sign-out submits a CSRF-protected form, clears the local session and navigates to the provider with an ID token hint and protected state. The callback returns to a fixed signed-out page. Older tickets without an ID token and provider failures fall back to a local-only notice.

1. Select **创建密钥**, name the caller, and select MCP, HTTP API, or both.
2. Search for one or more students (up to 100) and select subjects and permissions. The same subject set applies to each selected student. Use separate keys for different combinations.
3. Optionally set an expiry using browser local time. A blank expiry means no time limit. Save the returned bearer credential in the client secret store before closing the dialog. Only the SHA-256 digest is persisted.
4. For rotation or scope changes issue a replacement, switch the client and revoke the old key. The list includes the key ID, grant, last authenticated use, expiry and revocation time. Revocation takes effect on the next request. An in-flight operation can finish. Deleting a student removes its grant. A key with no remaining students cannot authenticate.

The migration `20261217000000_AddAgentKeys` adds `agent_key` and `agent_key_student`. Back up both with the learner database. An application rollback can leave the tables in place. Schema downgrade refuses to drop populated credentials.

## Client configuration

Use Streamable HTTP, URL `https://studia.example.org/mcp` and the header `Authorization: Bearer <issued-key>` on every request. For a direct LAN connection the URL is `http://<host>:5005/mcp`. Browser Origin headers are rejected. Do not put the secret in prompts or URL parameters. Portal secrets, archive Tool keys and Emenda keys do not authenticate MCP.

An example Codex configuration using an environment variable follows.

```toml
[mcp_servers.studia]
url = "https://studia.example.org/mcp"
bearer_token_env_var = "STUDIA_AGENT_KEY"
```

Start with `students:read` and `reports:read` for a learning assistant. Verify `tools/list` and call `list_students` before choosing a student UUID. Only granted tools are advertised. Calls check permissions independently. Pass student IDs as `studentId`. Report reads also take `subject` (1–9) and detail reads use `reportId`. Subjects are Chinese, mathematics, English, physics, chemistry, biology, history, geography and politics in that order.

| Tool | Required permission | Input and result |
|---|---|---|
| `list_students` | `students:read` | Granted IDs, names and grades |
| `get_student_context` | `students:read` | Student profile and currently open subjects intersected with the grant |
| `list_analysis_reports` | `reports:read` | Optional exact `term`, one-based `page`, 20 summaries per page |
| `get_analysis_report` | `reports:read` | Optional `revision`, latest if omitted |
| `list_report_revisions` | `reports:read` | Revision numbers, dates and reasons |
| `get_report_material` | `reports:read` and `reports:materials` | Required `revision` and `fileId`. Decode each Base64 chunk, follow `nextOffset` in bytes until null and check the full SHA-256 |
| `create_analysis_report` | `reports:write` | `studentId` and `report`. Set `expectedRevision` to 0 |
| `revise_analysis_report` | `reports:write` | Also supply `reportId`, the current expected revision and a complete replacement snapshot |
| `get_listening_calendar` | `listening:read` | Optional `month` formatted YYYY-MM, Beijing time |
| `get_listening_day` | `listening:read` | `date` formatted YYYY-MM-DD, optional one-based `page`, 50 entries per page |

Subject limits apply to reports and open subjects. Listening data has no subject field. Granting `listening:read` exposes the selected students' entire listening history. Keys with report read access receive learner-facing fields. Additional `reports:private` allows evidence and tutoring fields. Attachment metadata and content require `reports:materials`, with private and teacher files restricted to keys that also have `reports:private`. Writing never grants read access. A report or homework ID does not authorize reading the referenced work.

### Write example

Use the [archive request format](AnalysisArchive.md#external-authoring) with inline attachment bytes. The following minimal tool arguments assume an authorized student. Replace both example UUIDs. Keep the request ID and complete content identical on retries. A stale revision or changed retry fails. To analyze new work, create a new report with the earlier `previousReport` and `previousRevision`.

```json
{
  "studentId": "4f7510e4-f97e-4f67-9cad-9d87e75d00d7",
  "report": {
    "requestId": "f1f67e96-79e1-4034-b229-f29c929a94bd",
    "subject": 2, "term": "8A", "analysisDate": "2026-12-17",
    "expectedRevision": 0, "reason": "Initial review",
    "body": {
      "title": "Fractions", "summary": "Check common denominators",
      "scope": "Five exercises",
      "findings": [{"title":"Addition","assessment":"Review unlike denominators."}]
    },
    "files": []
  }
}
```

Each file uses `name`, `purpose`, `audience`, lowercase hex `sha256` and Base64 `content`. The archive limits apply (8 MiB per file, 12 MiB decoded total). The HTTP envelope limit is 20 MiB. Report saves preserve the author from the key name and never publish homework.

## HTTP compatibility

A key with HTTP permission uses the same bearer header and business grants. Expose only the exact authenticated routes a client needs.

- `GET /agent/v1/students` and `GET /agent/v1/students/{id}` serve the two profile reads.
- `GET /agent/v1/students/{id}/listening-calendar?month=2026-12` and `GET /agent/v1/students/{id}/listening-days/2026-12-17?page=1` serve listening reads.
- The [archive GET and POST routes](AnalysisArchive.md#http-contract) support HTTP agent keys. For a multi-subject key supply exactly one `?subject=2` on every archive request, including writes. A single-subject key defaults to its subject. The homework reservation PUT remains teacher-only.
- For the existing archive CLI use one student and subject, HTTP, `reports:read`, `reports:private`, `reports:materials`, and optionally `reports:write`. It requires the private audience and verifies attachments. Existing configured Tools and both Portal credentials retain their previous behavior.
