# Qoder integration plan (main-first)

Date: 2026-12-03. Baseline: main e8ae5e7. Reference only: origin/feat/qoder-monitoring 982e00e. New branch: feat/qoder-integration. No direct merge, no push, no public release without separate approval.

## Decisions
- Pure C# host; Qoder CLI native executable only. No Node/Python runtime dependency. Keep loopback pairing and service/Workshop release boundaries.
- Credit events, account quota, Token events and account identity are separate. Decimal credits, no conversion to tokens, no account pool summation or fabricated reset times.
- Preserve existing main 15-day Token trend, connectivity, settings and three default agents. Fourth slot defaults to none; six-slot architecture, four available providers. International first; China explicitly unsupported until verified, never monitor both editions simultaneously.

## P0 — protocol gate
- [x] Verify exact SDK framing against implementation; probe installed CLI 1.1.104 (discovered at %USERPROFILE%/.qoder/bin/qodercli/qodercli.exe, PATH).
- [x] Native stdio JSONL --sdk, QODER_AGENT_SDK_DAEMON=1; initialize v2 with qodercli auth, require daemon_queries_v1; get_usage_info; shutdown. No model prompts, automatic login, credential reading, or raw account data logging. Bounded output and timeout; kill only owned process tree.
- [ ] Verify actual usage shape and percentage units; separate SDK and desktop-log adapters, never infer by numeric magnitude. Test logged-in, missing/expired auth only in safe isolated conditions. If unverified, leave active source disabled and use passive fallback.

## P1 — backend
- [x] Selectively port Qoder credit parser, scanner, ledger, desktop quota, contracts, tests and SDK/config wiring from reference branch; retain main changes in overlapping files.
- [x] Add QoderCliDiscovery, QoderDaemonTransport, QoderCliQuotaClient, QoderCliQuotaSource; validated native executable, current-cli five-minute polling, structured error codes.
- [x] Prefer a fresh successful current-cli result, then desktop-global <=10 min; never combine pools, label source and unverified identity. Failed active queries must not hide valid fallback.
- [ ] Review scanner partial tail, replay/idempotence, optional original_credits semantics and large-file progress. No raw transcripts or secrets persisted.

## P2 — statistics/API
- [x] Keep independent decimal SQLite ledger; shared main natural-day/time-zone algorithm, consistent batch read for today/yesterday/rolling seven calendar days/month/year/15 daily buckets.
- [x] SnapshotPublisher + HistoryEndpoint publish typed credit usage; preserve existing token response contract and zero/unknown semantics. Coverage and freshness explicit; local billable credits not authoritative account deductions.
- [x] Extend connection.js, telemetry-adapter.js and renderer.js together for Credit history. Keep authorization/concurrency/range limits and cancel stale focus requests.

## P3 — STELLAR
- [x] Keep existing three-star triangle. Four-star wave: scale .58, [-.72,.08],[-.24,-.30],[.24,.30],[.72,-.08]. Five-star ellipse: scale .50, [0,-.52],[.66,-.16],[.41,.42],[-.41,.42],[-.66,-.16]. Six-star hexagonal ring scale .44. No connecting lines; only actual providers visible.
- [ ] Focused star centered and enlarged, other stars distributed without overlap; shared actual position for hit testing, empty space clears focus, settings drawer and slot state preserved. Test aspect ratios and transitions.
- [ ] Qoder green palette and small transparent emblem; do not redistribute third-party brand asset until license confirmed. Account percentage controls energy; zero paid credits = low energy, not collapse; no fictional 5h/weekly orbit; normalized Credits radiation independent of Token.
- [x] Reuse main history card with Credits labels/decimal formatting. Separate included/add-on/org balances and local billable/non-billable. Unknown is not zero.
- [x] Default slots codex,claude,antigravity,none across project.json, wallpaper-config and normalization; migrate old 3-slot settings without enabling Qoder automatically.

## P4 — verification
- [x] C# tests: replay/dedup, decimal precision, coverage/zero, day boundaries, batch consistency, parser/transport capability and cancellation, source failure/fallback, snapshot/history/auth and configuration.
- [x] JS tests: default slots, switching, source arbitration, decimals and 15-day trend, focus layout and legacy Token behavior.
- [x] Run dotnet test AIMonitoring.slnx -c Release, node --test wallpaper/stellar/*.test.cjs, git diff --check. Record real outputs, not inferred pass.
- [ ] Real CLI quota, Host browser + Wallpaper Engine CEF, 1080p/4K/wide layout, settings, reconnect and existing agents; no public release until separately approved and icon rights resolved.

## Progress
- [x] Compared main and reference; local main clean and aligned with origin/main e8ae5e7.
- [x] Installed independent native CLI 1.1.104 detected; actual path differs from old SDK local directory. No daemon query verified yet.

## Review addendum — Qoder branch audit (2026-12-03)

Evidence: user-supplied Qoder branch review, covering desktop worker 1.1.69 and 1.1.96-hotfix.11 / SDK 1.0.52. Findings about these older workers are not proof of behavior of installed independent CLI 1.1.104. This addendum supersedes conflicting assumptions above.

### P0/P1 authentication and quota
- [x] Keep route A: independent native qodercli --sdk; qodercli auth first. Desktop login does not establish CLI login. Never read or reuse desktop auth.v1.dat/jobToken, nor execute the desktop private obfuscated worker.
- [ ] Confirm authenticated and unauthenticated capability advertisements; a missing daemon_queries_v1 may mean auth not ready, not necessarily unsupported version. Distinguish structured auth_required/auth_expired/unsupported/query errors when evidence permits, otherwise report indeterminate capability. Never bypass capability check or auto-launch login.
- [ ] Test read-only credential expiry/recovery: older worker reportedly sets refreshStrategy=none. Do not promise one login is permanent or automatic renewal. Show explicit manual login required/expired; backoff repeated auth failures without hiding desktop fallback.
- [x] PAT authentication is out of scope for this integration (user decision). Use native CLI qodercli auth only; no desktop private worker, credential extraction, or automatic login.
- [x] Desktop log is a passive snapshot, not periodic account refresh; old data after 10 min is stale with last observed time, never a fresh value or zero. Do not open usage UI automatically. Live CLI remains single winner; label fallback/account verification and source error independently.
- [x] Separate desktop fraction (0..1) from SDK percentage points (0..100); verify actual native daemon payload. Test 0, 0.8, 1, 25, 100 and malformed/out-of-range values; cross-check used/total only if same pool and semantic match.

### P1b — Qoder session activity (new required workstream)
- [x] Add QoderSessionScanner and QoderSessionSource in AIMonitoring.Agents.Qoder; register Agent/qoder/<subject>/sessions in LocalAgents; keep independent source health from credits/quota. Reuse main AgentSession and snapshot aggregation; do not fabricate active sessions from account usage.
- [x] Read selected edition projects JSONL incrementally with bounded backward tail windows (1 MiB -> 4 MiB, safe maximum for large lines); skip subagents paths/sidechain records, incomplete last lines and non-conversation metadata. Never load whole large files (review observed 602 MB single file). Limit file count, time and memory; report coverage and unknown on incomplete scans. Do not export raw prompts, tool arguments, transcript text or local paths.
- [x] Recognize last meaningful user/assistant/error event, stop_reason, explicit tool names, and verified retry/queue progress timestamps; distinguish attachment/active-leaf and other metadata from actual progress; stale metadata must not reset activity timer. Test tool_result, repeated tool_use, partial streaming writes, malformed records, rotation and future timestamps.
- [x] Proposed default (implementation decision, user has not specifically selected this mapping): end_turn/stop_sequence => Idle; AskUserQuestion/ExitPlanMode or verified pending approval => NeedsUser within freshness bounds; user prompt/tool_result or ordinary tool_use with recent progress (<=5 min initial threshold) => inferred Working; ambiguous/stalled/error => Unknown; no recent activity (>20 min) => Idle only with adequate coverage. Thresholds tunable after real observation. Do not equate opening Qoder with Working, nor ordinary tool approval with confirmed execution.
- [ ] Ordinary tool approval vs execution is not distinguishable from JSONL alone. Optional desktop SQLite enhancement: verify schema, timing and state transitions with actual user-driven turns before using read-only bounded queries; no mutation, no raw message output, no auth files. Process presence is auxiliary only. Unsupported/missing DB must not break JSONL collection.
- [x] Render activity and quota as independent labels: Working/Idle/Waiting/Unknown badge and flow speed, separate Credits balance/freshness. Quota zero still does not imply collapse; idle star may have plenty of Credits. Maintain main other-agent behavior.

### Additional acceptance gates
- [ ] Verify logged-in and expired/missing auth behavior when safely possible. Never trigger login or send model tasks for quota verification.
- [ ] Session fixture tests for explicit questions, plan approval, finished response, ordinary tools, stale/error, tail metadata, sidechain, huge file and ongoing partial lines; actual Desktop/CLI user-driven turn observation before claiming precise approval state.
- [x] Regression: concurrent quota and credits failure must not suppress session status; stale desktop quota shown with timestamp, not live; no account token exposure. Keep release gates and three default stars.

### Confirmed authentication policy (user decision)
- Expired CLI credentials are acceptable. Require the user to log in again manually using Qoder CLI; the host never opens a browser, launches a login dialog, runs login commands, or manages token renewal.
- Continue bounded silent quota polling at the normal five-minute cadence so manual re-login automatically restores quota without host restart. No aggressive retries.
- Show missing/expired auth explicitly where distinguishable; preserve fresh desktop-log fallback and separate local Credits/session collection. Never fake a zero balance or hide local statistics because account quota failed.
- PAT and desktop private worker authentication are excluded from the implementation scope.
## Implementation and evidence — 2026-12-03

- [x] Selectively ported the non-overlapping Qoder modules; resolved shared files at file/hunk level, preserving main history, settings and connection code. No git merge, no push.
- [x] Native CLI probe: initial handshake without mandatory capability returned INVALID_REQUEST. SDK 1.0.61 declaration/source confirmed control frames and required multi_session_v2. Second probe against installed CLI 1.1.104 returned protocol v2, daemon_queries_v1 and usage; add-on used/total confirmed percentage-point semantics. Formal C# probe also succeeded, with included/add-on and overall percentage present. No account IDs or raw usage exposed.
- [x] Implemented native discovery, bounded transport, process job containment, 5-minute current-cli source, auth/error projection, explicit source-specific percentages; desktop fallback and stale snapshots separate from live energy.
- [x] Implemented shared calendar, independent decimal batch totals, optional original credits, calendar periods, 15-day API and credit UI. Session source reads bounded tails, maps completed turns Idle, explicit questions/plan approval NeedsUser, infers Working for fresh prompts/tools, never equates process presence with working.
- [x] Implemented 4-wave/5-ellipse/6-ring, no duplicate focused satellite positions, fourth slot defaults none in all three config paths. UI supports real quota, history, independent activity and failure explanations.
- [x] Verification so far: 180 C# tests and 39 JS tests passed; synthetic native daemon scenarios success, auth-required, auth-expired, no-capability, malformed, oversized and cancellation all passed with child exited. Actual C# quota succeeded on native CLI 1.1.104. Real local scan (temporary ledger) discovered 17 files, 67,639 + 13,260 complete lines, zero final failed/deferred, 3 session candidates with zero failures/deferred. Today/month/year available. git diff --check clean (line-ending normalization warnings only).
- [ ] Real expired/missing login behavior not induced on user's authenticated CLI; synthetic daemon covers structured errors. No credentials altered. Real ordinary permission approval vs execution, desktop SQLite enhancement and China edition remain unverified.
- [ ] Actual Host service port 18765 is in use; do not stop the user's current Host. Run a separate live Host/Wallpaper Engine test only after explicitly arranging replacement or a safe isolated environment. Actual CEF 1080p/4K/multi-monitor visual/performance regression and icon redistribution permission remain release gates.

- [x] Snapshot/HistoryEndpoint fixture added and passed, including isolated decimal 15-day response, expired auth historical view, and independent idle session state. Final baseline 180 C# tests.
- [ ] User's running Host remains untouched (port 18765 occupied). Upgrade/start candidate and perform authorized live wallpaper validation separately; no claim of release acceptance or visual parity yet.

- [x] Local portable candidate built on Lemon-PC: artifacts/stellar-qoder-local-test (Host, Tray, Wallpaper, SHA256SUMS); build exit 0. Existing Debug tray/Host remain running and unchanged. User will manually exit old tray, start candidate and inspect slot 4, real Credits and trend; no public distribution or merge.
Local test: both global and CN directories exist; legacy discovery intentionally abstains. Backed up config and explicitly selected global agents.qoderHome for manual testing, with other provider settings verified unchanged.


## Global / CN edition implementation — 2026-12-03
- [x] Native CN CLI 1.1.104 verified: daemon v2, multi-session, account query, percentage points; formal C# Global and CN queries both succeeded.
- [x] WinForms Agent monitoring settings, per-user edition preference, controlled Host restart, separate native executables/homes/ledger files/desktop sources; no automatic login.
- [x] Frontend edition labels and source/history isolation; 182 C# and 40 JS tests passed. Debug build succeeded with no warnings/errors.
- [x] Updated the existing local WE project with inline CSS and latest assets, preserving Workshop ID, visibility and compatible property values; backup in artifacts. No upload.
- [ ] CN local history has no observed JSONL files at test time; desktop CN log inspected has HTTP metadata but no usable account-credit summary, so CLI is the verified source. Actual WinForms click/restart and CEF validation remain manual.

## Main integration acceptance — 2026-12-03
- User accepted the integration and requested merging the entire feature into main. Both CLI editions queried successfully in C#; 182 C# and 40 JS tests passed again. Global history verified earlier. CN projects has no transcript JSONL; desktop turn_credits is empty, so history is correctly unknown. User elected to defer changes to history collection. Previous unverified CN statements above are historical and superseded by the Global/CN implementation section.
- Current scope: local source integration, not a public release. Keep the third-party icon redistribution gate and remaining detailed runtime checks. No public release or Workshop upload.
