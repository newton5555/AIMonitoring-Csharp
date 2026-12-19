# AIMonitoring

[English](README.md) · [简体中文](README.zh-CN.md)

**STELLAR turns your desktop into a live constellation of your AI tools.** This animated Wallpaper Engine wallpaper visualizes local activity and available quota for Codex, Claude Code, Antigravity, and Qoder.

![STELLAR animated wallpaper preview](wallpaper/stellar/preview.gif)

*Six-second, full-desktop preview at 960 × 540. The local usage panel is hidden in this public capture.*

- **Wallpaper:** [Subscribe on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3849464598)
- **Windows Host and updates:** [Download the latest STELLAR](https://github.com/newton5555/AIMonitoring-Csharp/releases/latest) · [Setup and release notes](docs/RELEASE-0.0.3.md)

Steam Workshop provides the animated wallpaper; this GitHub project provides the optional Windows Host, setup guide, updates, and source code. Use both together for live local data, or subscribe to the wallpaper alone to see its labeled demo animation.

**Workshop review:** New or updated Web wallpapers may be temporarily hidden and marked incompatible while Steam's anti-spam check runs. This status alone does not mean the wallpaper package is broken. Wallpaper Engine says to wait for the check to clear; do not delete and re-upload the item. See the [official troubleshooting note](https://help.wallpaperengine.io/en/interface/exclude.html).

Without the Host, STELLAR shows its clearly labeled animated demo. With the Windows Host running, the wallpaper can show supported local usage and quota sources after connecting. Data stays on your computer: the Host listens on loopback, and provider credentials are not included in the wallpaper or sent to a remote STELLAR service.

Official product names and marks, including Codex, Claude Code, Antigravity, and Qoder, belong to their respective owners. They are used to identify supported integrations; STELLAR is an independent community project and is not endorsed by those providers.

The repository also contains a UI-independent .NET SDK and runtime for local AI activity, consumption, and subscription quota data. See [architecture and roadmap](docs/architecture.md).

```sh
dotnet test AIMonitoring.slnx -c Release
dotnet run --project src/AIMonitoring.Cli -- watch
```

The CLI supports opt-in local Codex and Claude Code transcript monitoring, persistent consumption, and Codex quota monitoring. See [architecture and roadmap](docs/architecture.md).

AgentIsland-Csharp is a downstream consumer, not a dependency.

## STELLAR for Wallpaper Engine

The [Steam Workshop listing](https://steamcommunity.com/sharedfiles/filedetails/?id=3849464598) is the wallpaper entry point. This GitHub repository provides the optional Windows Host, updates, setup instructions, and source code. The Host is optional: the wallpaper remains animated in demo mode when the Host is not running. See [0.0.3 release and setup notes](docs/RELEASE-0.0.3.md).

For versioning and automated builds, see [the release process](docs/RELEASING.md).

## Monitoring in 0.0.3

Open **Agent 监控设置** in the tray to diagnose Claude Code’s status line, query Antigravity, or choose Qoder Global or CN. AGY polling is optional and disabled by default. Local usage and subscription quota can be available independently. See [upgrade and troubleshooting steps](docs/RELEASE-0.0.3.md) and [Qoder sources](docs/QODER_MONITORING.md).

To run this exact wallpaper version, import `Wallpaper/index.html` from the Windows ZIP or `index.html` from the Workshop ZIP. Steam distribution follows its own update schedule.

## Codex local consumption (experimental)

```sh
dotnet run --project src/AIMonitoring.Cli -- codex-scan <codex-home> <local-db-path>
````
The opt-in command scans local sessions and archived_sessions and prints aggregate usage only. Repeat to resume from SQLite checkpoints. Nonzero failed/deferred counts mean the import is incomplete. Subscription quotas are collected separately.

For scheduled monitoring of local sessions and consumption:

```sh
dotnet run --project src/AIMonitoring.Cli -- watch-codex <codex-home> <local-db-path>
```
Session snapshots contain local session IDs and project paths. Keep the database and output local. Session activity is an inference from transcript boundaries, not proof of process ownership.

## Local consumption reports

```sh
dotnet run --project src/AIMonitoring.Cli -- codex-report <db> 2026-11-01 2026-12-01 day-model
```
Dates are UTC, with an exclusive end date. Grouping: total, day, model, session, day-model, session-model. An optional JSON price table (model grouping required) provides caller-supplied API-equivalent rates; no prices are bundled. Example schema with **fictional** rates:

```json
{"currency":"USD","models":[{"model":"example-model","inputPerMillion":2,"cachedInputPerMillion":0.5,"outputPerMillion":8}]}
```
Costs are estimates, not actual Codex subscription charges. Unknown models, rates or required cache metadata are unpriced and prevent a complete estimate. Results are local; session grouping contains session IDs.

Scheduled consumption uses a round-robin batch budget (64 attempts, four per file, five-second soft ingestion budget) to reduce starvation. Coverage counters distinguish failed and deferred files; the totals may be incomplete until all backlog is processed. A one-shot scan is still available for explicit imports.

## Codex subscription quota (experimental, read-only RPC)

```sh
dotnet run --project src/AIMonitoring.Cli -- codex-quota <absolute-codex-executable> <codex-home>
dotnet run --project src/AIMonitoring.Cli -- watch-quota <absolute-codex-executable> <codex-home> <account-key>
```
Use an explicitly trusted native Codex executable and your existing authorized Codex home. The one-shot command returns quota and a pseudonymous account key when the server supplies account identity. If null, the preview is unbound and fixed-account monitoring is unavailable. No credentials are read or exported by AIMonitoring. Subscription usage is independent of the local token ledger; credits are not dollars. No reset redemption or account switching.

## Account history

Use a separate database from the agent ledger. Local config example (replace placeholders with the trusted executable path, authorized home and account key from codex-quota):

```json
{"accounts":[{"accountKey":"<64 hex characters>","executable":"<absolute executable path>","codexHome":"<absolute Codex home>","enabled":true,"intervalSeconds":300}]}
```

```sh
dotnet run --project src/AIMonitoring.Cli -- watch-accounts accounts.json quota.db
dotnet run --project src/AIMonitoring.Cli -- quota-history quota.db <account-key> 2026-11-01 2026-12-02
```
History is sampled and account-bound; dates are UTC and end exclusive. Config is loaded on startup, not hot-reloaded. Keep configuration and history local. No credentials or auto-switching are supported. No automatic deletion.

Use `accounts.json` or `accounts.local.json` for local account configurations; these filenames are ignored by Git. Quota and consumption database types are validated independently.

## Claude Code local consumption (experimental)

```sh
dotnet run --project src/AIMonitoring.Cli -- claude-scan <claude-home> <usage-db>
dotnet run --project src/AIMonitoring.Cli -- watch-claude <claude-home> <usage-db>
dotnet run --project src/AIMonitoring.Cli -- claude-report <usage-db> 2026-11-01 2026-12-02 day-model
```
Consumption includes subagent transcripts; session monitoring excludes them. Input includes cache creation and cache reads; Claude pricing uses explicit lifetime-specific cache-write rates when provided. Conflicting revisions are reported as failed files. No subscription or credentials are read.

Consumption schema v3 independently records Claude cache creation as a subset of total input. Existing ledgers migrate without losing events or cursors; old unknown cache-write fields remain unknown unless a matching replay enriches them. Claude lifetime-specific pricing is available when all required rates and token breakdowns are known.

Initial Agent release scope: Codex and Claude Code. `watch-agents <codex-home> <claude-home> <usage-db>` monitors both with independent session and consumption sources. Claude session state is a bounded transcript inference, not guaranteed live activity.

## SDK package consumer

The initial SDK targets net10.0. Build packages locally with `dotnet pack AIMonitoring.slnx -c Release -o artifacts/nupkgs`; package smoke tests consume AIMonitoring.Sdk from a local feed. No NuGet publication is implied. Register the opt-in providers via `services.AddAIMonitoringLocalAgents(new(databasePath, codexHome, claudeHome));`. Query `IMonitoringReader` and `IConsumptionQueryReader` from the host. The public Claude Code status-line quota preview (`claude-quota-preview`, JSON on stdin) extracts only five-hour/weekly fields. It is unbound, not a fresh authenticated poll or a historical account sample, and is absent when the producer does not supply rate limits. Do not replace a user's status-line settings automatically. See https://code.claude.com/docs/en/statusline.

For a .NET 8 consumer, `watch-agents-jsonl <codex-home> <claude-home> <usage-db>` provides local version-1 NDJSON snapshots (camelCase, named enums). See samples/AIMonitoring.Net8Smoke for a process-boundary test. This is not a drop-in replacement for AgentIsland's UI adapter; session paths and IDs remain local. The package smoke sample restores only AIMonitoring packages from the local feed via its NuGet.Config.

### Optional passive Claude quota feed

A caller may configure a trusted Claude Code status-line command to pipe JSON into `AIMonitoring.Cli claude-statusline-capture <local-file>`, then monitor the sanitized capture via `watch-claude-quota <local-file>`. The producer must be explicitly configured; AIMonitoring does not overwrite settings or launch an inference request. Only quota windows and capture time are saved. This is an unverified producer feed, not account-bound history. A capture older than ten minutes is stale by default. See the official status-line docs before integrating with an existing status line.

Schema v4 stores the one-hour cache-creation subset; five-minute creation is derived from the known total. For Claude model pricing add `cacheCreationFiveMinutePerMillion` and `cacheCreationOneHourPerMillion` to the JSON model rate entries. No real price table is bundled. Unknown cache lifetime with unequal rates means an incomplete estimate; token-only estimates do not represent the subscription charge or server tool fees.

## Unified local monitoring service (P8 preview)

Use an explicit local configuration file named `monitoring.local.json` (ignored by Git). Example with placeholder absolute paths; enable quota sources only when authorized:

```json
{"agents":{"databasePath":"/absolute/local/usage.db","codexHome":"/absolute/local/codex","claudeHome":"/absolute/local/claude"},"timeZoneId":"Australia/Sydney","claudeStatuslinePath":"/absolute/local/claude-quota.json"}
```

For optional Codex account-bound quotas add `codexAccounts` (same object as accounts.json above) and a distinct absolute `quotaHistoryPath`. Paths are explicit and startup-only. Claude capture remains unverified and is not recorded as account history. Set a caller-generated random base64url or hex secret in the local process environment `AIMONITORING_API_TOKEN` (32–256 characters). Run:

```sh
dotnet run --project src/AIMonitoring.Service -- /absolute/local/monitoring.local.json
````

Authenticated GET `http://127.0.0.1:18765/api/v1/snapshot` with `Authorization: Bearer <secret>`. Loopback IPv4 only, exact Host, Origin headers rejected by default. The [native tray controls](docs/p8-service.md) also require authentication. Explicit loopback browser origins may be enabled as described below. Do not expose the port or share the secret. The frame is refreshed every five seconds; 503 until initial publication. Local agents and subscription quotas are separate arrays. Health states are pending/fresh/failed/stale/disabled; last-good observations are retained, not proof of current availability. AccountVerified describes the last successful identity-bound quota sample. Coverage counters are current scan coverage, not a guarantee of complete historical data. Statistics are event-time half-open periods in an explicit time zone (local default), Monday week start, UTC storage. Late imports may revise historical totals. Recent tokens are event-time sums, not measured instantaneous throughput. Each period is a separate ledger read; lifetime is the previous collected ledger total. No project paths or session IDs are returned. Wallpaper Engine compatibility, long-duration acceptance and real Claude quota validation remain open.

The snapshot includes explicit remaining percentage, used percentage, reset timestamps and duration seconds for each reported quota window. Session activity is an inference and becomes Unknown when its source is not fresh. An old successful quota sample can still have AccountVerified=true while its health is stale or failed; consumers must use both fields. The service removes its API token from the process environment after hashing it, before starting provider subprocesses.

### Optional local browser client and latest-state stream

`GET /api/v1/stream` uses Server-Sent Events (event name `snapshot`, JSON data matching the snapshot endpoint). Use an Authorization header, e.g. a streaming fetch client rather than native EventSource, which cannot set that header. At most 16 simultaneous streams; latest-state updates/heartbeats every five seconds, slow writes time out, no durable replay. Reconnect using a new snapshot. No WebSocket or remote listener.

For an explicitly trusted browser development server, set `AIMONITORING_BROWSER_ORIGINS=http://127.0.0.1:3000;http://localhost:5173` to exact origins (maximum eight). Default is no origins. No public origin, wildcard, opaque file origin, cookie auth or query-string tokens; every data request needs the secret. The browser preflight permits only GET and Authorization. Keep the token out of distributed wallpaper assets. Actual Wallpaper Engine client origin/permissions still need validation; do not disable browser security.

To create a new local configuration without manual JSON entry, run `dotnet run --project src/AIMonitoring.Service -- --init /absolute/local/monitoring.local.json`. This discovers only existing local home directories (CODEX_HOME / CLAUDE_CONFIG_DIR overrides, otherwise .codex / .claude under the profile), writes a new config with a local usage.db path and system time zone, and refuses to overwrite. No provider is launched or quota source enabled by initialization. Review the generated config before starting. Configuration edits require restarting the host.

See [P8 service protocol and acceptance](docs/p8-service.md) for the UI integration contract and verified baseline.
