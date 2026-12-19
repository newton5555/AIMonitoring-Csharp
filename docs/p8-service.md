# P8 local monitoring service — interface and acceptance

## Scope

The Windows Host serves Codex, Claude Code, Antigravity and one selected Qoder edition. See [0.0.3 setup](RELEASE-0.0.3.md) for the portable build.

The native tray sends authenticated POST requests to `/api/v1/quotas/{provider}/refresh` for `claude`, `qoder` or `antigravity`. These routes reject browser Origin headers and query strings. Claude re-reads the status-line capture. Qoder checks configured sources. AGY starts a read-only CLI query when enabled. Requests within 30 seconds reuse the previous AGY attempt or return a cooldown for Claude and Qoder. Read the next snapshot for the result.

## Run

`dotnet run --project src/AIMonitoring.Service -- --init <absolute path to monitoring.local.json>`

Review the generated paths; quota sources are explicit opt-in. To start, set a strong random secret in AIMONITORING_API_TOKEN, then run the service with the config path as its single argument. The secret is removed from the service process environment before provider subprocesses start. Do not put it in a distributed client, URL, repository or logs. Exact loopback origins are optional via AIMONITORING_BROWSER_ORIGINS.

- GET http://127.0.0.1:18765/api/v1/snapshot
- GET http://127.0.0.1:18765/api/v1/stream (SSE)
- Authorization: Bearer <local secret>
- 503: initial frame not published; 401: missing/invalid secret; 403: unexpected host/origin; 429: stream limit.
- Streaming fetch or a native client can send the Authorization header; native browser EventSource cannot. Frames are latest-state, not a durable event stream. Reconnect using the snapshot. No remote access, opaque file origins or wildcard CORS.

## Data contract (version 1)

| Field | Meaning |
| --- | --- |
| protocolVersion / generatedAt | Version and UTC frame generation time |
| agents[].provider | codex or claude |
| agents[].activity | Unknown, Idle, Working, NeedsUser; inferred session activity |
| agents[].sessionCount / workingCount / needsUserCount | Nullable last collected counts |
| agents[].sessions / consumption | Separate health: state, observedAt, lastAttempt, nextRefreshAt, consecutiveFailures |
| agents[].coverage | Current scanner discoveredFiles, failedFiles, deferredFiles; not a guarantee of historical completeness |
| agents[].recordedLifetime | Last collected persisted lifetime token totals |
| agents[].statistics | Nullable: asOf, timeZoneId, localDate, today, yesterday, weekToDate, lastMinute, lastFiveMinutes, lastHour, recentTokensPerSecond |
| each statistics period | fromInclusive, toExclusive, totals, totalTokens |
| totals | eventCount, inputTokens, outputTokens, cachedInputTokens, reasoningTokens, cacheCreationTokens, cacheCreationOneHourTokens, cacheCreationFiveMinuteTokens; optional subsets remain null when unknown |
| agents[].statisticsError | Null or sanitized StatisticsUnavailable |
| quotas[].provider / sourceId | Independent subscription source identifier, not a local agent account attribution |
| quotas[].accountVerified | Last successful identity-bound Codex observation; false for passive Claude |
| quotas[].health | Same state/age contract; expired reset timestamp conservatively marks fresh sample stale |
| quotas[].windows[] | name, limitId, slot, usedPercent, remainingPercent, resetsAt, durationSeconds |
| quotas[].credits / ordinaryUsageAllowed / availableResetCredits | Optional reported subscription metadata; unknown remains null |

Use fresh data only for live state changes; retain last-good data as explicitly stale/failed. No reset may be inferred solely from a countdown reaching zero. Identify the intended account and limit bucket explicitly before selecting five-hour or weekly windows (duration 18,000 or 604,800 seconds when reported). Do not silently combine different accounts or model buckets. For Claude, status-line capture can contain quota but is unbound and does not prove account ownership or fresh authenticated polling.

Today is a local calendar day in the configured time zone; Monday starts the reporting week. Rolling periods use event timestamps, not ingestion time. Total tokens are normalized input plus output; cache and reasoning are subsets. Late imports can revise history and recent-window sums; recentTokensPerSecond is a 60-second event-time average, not measured real-time inference throughput. The SQLite implementation reads all seven periods for each provider in a single read transaction (consistentRead=true); other stores may fall back to separate reads. Providers and quota observations are not a globally atomic snapshot. Existing UTC grouped historical reports remain available via CLI/SDK.

No project paths, raw transcripts, session IDs, credential material or local-machine subject are emitted by the service projection. Subscription source identifiers remain local pseudonymous IDs.

## Verified baseline

Code baseline: `0e3cb816a174b697248cb0e030c7666428263388`.

- [CI run 46579950022](https://github.com/newton5555/AIMonitoring-Csharp/actions/runs/46579950022): all six OS/SDK combinations succeeded, including each local HTTP/SSE service process probe.
- Windows Release build: zero warnings/errors, 97/97 tests.
- Local process probe: fixture agents and passive quota, 401/403 boundaries, exact allowed origin/preflight, rejected extra endpoint configuration, two SSE snapshots and reconnect passed. Probe intentionally kills its own child; not a graceful shutdown test.
- Real Windows service short smoke: 50.82 s measured, 10 distinct frames, 29 successful dual-agent reads, both session/consumption sources fresh, both statistics available, zero failed files. Codex backlog drained; Claude had eight deferred files at last sampled frame. One verified Codex quota source was fresh. Peak sampled service working set 115.68 MiB, private memory 81.4 MiB, cumulative service CPU 5.19 s. Child processes are not included in the resource totals. This is a short smoke, not a soak or full-backlog acceptance. Temporary databases removed and service stopped; no real usage values or account identifiers recorded.

## Remaining P8 gates

- Real Claude status-line producer/account verification: the checked user settings had no statusLine configured. Do not overwrite or enable it automatically. A passive feed remains unverified even if a live payload is available.
- Config initialization and startup-only persistence implemented; no hot reload, service installer, settings UI or auto-account setup.
- Long-duration resource/format drift, high-volume ingest, real multi-account behavior, graceful service shutdown and backpressure stress acceptance still required.
- Actual Wallpaper Engine origin/client compatibility not verified. Do not weaken local authentication for a file-origin client.
- Public NuGet release and AgentIsland integration deferred.

## Local daily history (P8 second increment)

`GET /api/v1/consumption/{codex|claude}/days?from=2026-11-01&to=2026-12-01` uses the configured local time zone and an exclusive end date. Maximum 92 days, from 1970 through the current day; today is clipped at the query time. Each date is present even if no events are recorded. The response includes provider, cached consumption health/coverage and history (asOf, timeZoneId, fromInclusive, toExclusive, days[{date,period}], consistentRead). Historical zero means no recorded events, not proof of no usage. 503 before initial ingestion or when storage fails; 400 invalid date range; 404 disabled/unknown provider; 429 when two history readers are occupied. No session IDs or caller-chosen source identities. SQLite reads one per-provider read snapshot; coverage is from the previously published frame and not a completeness guarantee. No quota history HTTP endpoint yet. Windows Release build and 101/101 tests passed; local service probe passed.

## Supervised service lifecycle

A native parent may start the service with `<config> --stop-on-stdin-close`, redirect stdin and keep the pipe open. Closing its write end requests the normal host shutdown, including active SSE cancellation. Standard unsupervised console mode is unchanged. No network stop endpoint. The pipe is not a command channel; received bytes are discarded. If the parent leaks another writer handle, EOF may not arrive. Startup and provider shutdown remain subject to cooperative cancellation. The process probe now exercises EOF with an active stream and requires exit code zero; Four Linux/macOS combinations passed; Windows CI remained in progress at the time of this record.

## P8 second increment acceptance evidence

Code baseline: `236737d1118e49ba175cdfc17d71f34785eb56d5`. [CI run 46581536480](https://github.com/newton5555/AIMonitoring-Csharp/actions/runs/46581536480).

- Local Windows Release build: zero warnings/errors, 101/101 tests passed.
- Added repeated overlapping-range reads during 30 concurrent committed events, individual-vs-batch totals, cancellation and range limits, DST 23/25-hour day history, empty buckets and current-day cutoff.
- The actual service process probe passed (synthetic providers), including invalid and duplicate history query parameters, unknown providers, bearer/CORS boundaries, two-date history on both agents, SSE reconnect and normal exit with an active stream after closing supervisor stdin. Local build/test/probe command exited 0.
- No global atomicity across providers; a history query has one provider read snapshot, but coverage is an earlier published scan. Rolling event-time usage may change due to late imports. No HTTP quota-history yet; long-duration/high-volume/backpressure tests and real Claude capture remain open.

## Account-bound quota history (P8 third increment)

`GET /api/v1/quotas/history?sourceId=<codex-account-key>&from=2026-11-01&to=2026-12-01&pageSize=100` (Bearer auth). Dates are **UTC**, end exclusive, 1–92 days; pageSize defaults to 100, max 100. Use the exact configured Codex sourceId from snapshot; disabled or unknown accounts return 404, malformed queries 400, storage unavailable 503, two concurrent history requests occupied 429. NextAfter is nullable UTC timestamp; URL-encode it as `after` on the next request with the same account and date range. Samples expose the same normalized windows as live quota plus observation time, plan and optional credit metadata. No credentials or paths. AccountVerified describes identity-bound stored samples, not current freshness. Samples are not a billing ledger or proof of precise reset times; pages are separate read snapshots. Passive Claude captures cannot be queried as account history. Tests pending.

Third-increment process probe now accepts the built synthetic Quota.Probe native apphost as its second argument (no real account/network), starts and restarts the service with a nonzero Claude transcript fixture and an identity-bound synthetic Codex quota. It checks quota pagination and token deduplication after restart, holds sixteen SSE streams, expects 429 on the seventeenth, checks cached reads and history under saturation, and verifies slot recovery and graceful exit. This tests connection capacity and disposal, not a fully stalled TCP write or a long soak. Results pending.


### AGY and Claude quota history

Live percentages and reset times come only from one fresh source. The optional
`historicalQuotaWindows` frame field contains separate, unverified
observations: provider, source, observation time, and one window. Clients must
label these values as historical and not use them for live graphics, reset
countdowns, or account attribution. A missing or partial observation never
overwrites another valid window. A genuine recorded 0% remains distinct from
an unknown value.

The local AGY archive keeps the last valid observation per source and window
across Host restarts; the Host can read the old archive format. Claude retains
recently observed windows in memory for this Host process only. Claude still
reads the CLI statusline passively: installing a statusline or rereading its
file is not an account quota query. Account identity is not verified by either
feed; elapsed windows, failed reads, and account changes must not promote old
samples to current values.

AGY refresh remains explicitly user-initiated. If the public homepage cannot
be reached within the preflight, the Host does not start the CLI and reports
that connectivity was not confirmed (not a definitive offline or account
state). Timeouts and unrecognized output are separate; verification-required
guidance is shown only for recognized explicit authentication or eligibility
errors. The Host does not schedule CLI login or model requests.
