# Login Quotes

The student sign-in page shows one motivational line under its overline. Lines come from a rotation pool that Student owns (ADR-0030 consequences; maintainer decision of 2026-11-06): an administrator asks the AI for candidates in the User Portal console, picks the ones to keep, and can add, switch off or delete lines by hand.

The line rules and the AI generator are the shared [LoginQuotes.Shared](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/ruoyu.common/docs/bff-shared/LoginQuotes.md) library; Teacher Portal keep their own pools with it.

## Behavior

- **Display.** Each time the sign-in page opens for a signed-out visitor, User Portal asks for one enabled line chosen at random (`ORDER BY random()`), and the page shows it. When the pool has no enabled line, or Student does not answer within 2 seconds, the page shows its default line (把每一次订正，都变成下一次的底气。); the title stays empty until one of the two is known, so the default never flashes before a pooled line. A one-line quote is broken after its first full-width comma, as the default is.
- **A line** is 2–40 characters after removing invisible format and control characters, trimming and collapsing inner whitespace, unique by exact text, enabled or not, and records whether it came from the AI or was added by hand.
- **AI candidates are not stored.** `generate` returns up to 20 new lines; only the ones an administrator adds join the pool. Lines already in the pool, duplicates and lines outside 2–40 characters are dropped. The prompt asks for warm, concrete lines about correcting mistakes, vocabulary and listening, without ranking, exam anxiety or parental pressure, and may carry an optional theme of up to 60 characters.

## HTTP contract (internal)

| Route | Answer |
|---|---|
| `GET /api/login-quotes/random` | `{ success, data: { text } }`; `text` is null without an enabled line |
| `GET /api/login-quotes` | `{ success, data: { items: [{ id, text, enabled, source, createdAt }], aiConfigured } }`, newest first |
| `POST /api/login-quotes` `{ texts, source }` | Adds 1–50 lines in one statement (`source` `manual` by default, or `ai`); answers `{ added, skipped }`, where `skipped` counts lines already in the pool or repeated in the request. Any invalid line is `400`. |
| `PUT /api/login-quotes/{id}` `{ enabled }` | Switches a line on or off; `404` when unknown |
| `DELETE /api/login-quotes/{id}` | Deletes a line; `404` when unknown |
| `POST /api/login-quotes/generate` `{ count, theme }` | `{ success, data: { candidates } }`; `count` 1–20 (default 10). `503 { errorKind: "ai_not_configured", message: "ai_not_configured" }` without a usable provider, `502 { errorKind: "ai_unavailable" \| "ai_invalid_response" }` when the provider fails or answers without a JSON string array. |

User Portal calls these routes: the anonymous `GET /api/auth/login-quote` for the sign-in page (2 s budget), and its [administration console](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/user_portal/docs/modules/AdminConsole.md) for the pool (60 s budget for `generate`). Like Student's other administrative routes they are anonymous on the internal network; `generate` spends AI provider tokens, so it must stay unreachable from outside.

## Storage

Table `login_quote` (`id`, `text` varchar(40) with a unique index, `enabled`, `source` `ai` or `manual`, `created_at`), created by migration `20261107000000_AddLoginQuotes` and converged at startup by `LoginQuoteSchema`. The lines are presentation content, not learning data, and are not part of any other context's contract.

## Configuration

`LoginQuoteAi` (OpenAI-compatible, through `Ruoyu.Study.Ai.Shared`): `ApiKey`, `BaseUrl` (absolute http or https), `Model`, and optionally `TimeoutSeconds` (default 25) and `MaxRetries` (default 0); requests ask for at most 1500 tokens. Without all three of key, base address and model the service starts normally, `aiConfigured` is false and administrators add lines by hand. One generate call therefore takes at most about 25 seconds, inside User Portal's 60 s budget. `start.sh` passes `LOGIN_QUOTE_AI_API_KEY` / `_BASE_URL` / `_MODEL`, defaulting to the provider Mistake's analysis uses (`VL_API_KEY`, `VL_API_BASE_URL`, `VL_MODEL`).

## Verification

- `dotnet test src/services/ruoyu.student/src/Tests --filter LoginQuote`: line rules and the answer parser without a database; with `STUDENT_SCAN_TEST_CONNECTION`, the routes against real PostgreSQL and a fake AI provider (add and skip, toggle, delete, random enabled line, candidates that skip known lines and store nothing, missing and failing provider).
- `python3 tests/deployment/test-login-quote-ai.py`: the start script's provider defaults.
