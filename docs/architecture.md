# Architecture

AIMonitoring is independent of AgentIsland and UI frameworks.

- Core: immutable domain observations, source identity, reader and collector interfaces.
- Runtime: one serial polling loop per source, failure isolation, last-good snapshots, cooperative cancellation.
- Agents: local process/session/log/token adapters. Local token use is not subscription quota.
- Subscriptions: authorized account/plan/quota/balance adapters; account identities independent of machine identity.
- Host: Generic Host composition and DI registration; embeddable in downstream applications.
- CLI: headless diagnostic client.

The initial release is a foundation, not a production monitor. LocalProcessSource detects processes only and deliberately reports unknown activity and tokens. SubscriptionSource is an adapter contract, not a working remote quota integration. No credential acquisition or persistence is implemented.

## Next steps

1. Add explicit per-source enable/disable, manual refresh, reset-aware scheduling, bounded concurrency and deterministic clock tests. Timeout is cooperative: an uncooperative provider can block its own loop.
2. Add SQLite transactional consumption ledger and file cursors; handle truncation, rotation, replay, partial lines and crash recovery.
3. Port Codex transcript parsing and supported account quota reads from AgentIsland with attribution and fixture tests; do not infer account identity from current login.
4. Add freshness semantics, typed failures and snapshot subscriptions, then other providers.
5. Long-running resource benchmarks, package API review and NuGet publishing.

No UI, IPC, automatic account switching, or credentials in snapshots/logs. Do not declare production readiness before fault-injection and actual provider validation.

## P0 foundation acceptance

The initial bootstrap commit efb348e passed all six CI jobs (run 46415742145). SDK selection is now explicitly pinned per CI job; the target framework remains net10.0. P0 acceptance includes duplicate/invalid registration rejection, independent agent and subscription sources, failure retention, JSON polymorphic round-trip, empty host lifecycle, and cooperative cancellation on host shutdown. Each snapshot is immutable per source, not a transactional global view. Source keys and intervals are captured once at registration; dynamic reconfiguration belongs to P1. Process discovery does not fabricate session IDs. Providers must cooperate with cancellation; shutdown cannot forcibly terminate arbitrary in-process code.

P0 does not claim real provider integration, durable storage, or production-grade resource measurements. P0 accepted: commit d0a9ca5 passed CI run 46416234329.

## P1 runtime control (first increment)

- IMonitoringController exposes enable/disable and coalesced manual refresh. Registration remains fixed for the lifetime of a host; enablement is in-memory only.
- Each source has one loop and one active attempt. Disable increments generation, cancels waiters and requests cooperative cancellation. Re-enable waits for the old provider call to exit; late results cannot publish. Last successful data is retained and explicitly marked disabled.
- A global collection semaphore limits simultaneous provider calls (default four). The deadline starts after acquiring a permit. Caller cancellation does not cancel shared collection. An uncooperative provider holds its permit until it exits; this is intentional to avoid unbounded orphan tasks.
- Tests cover caller cancellation, coalescing, stale results and cross-source concurrency. Next: retry/backoff, reset-aware schedule, subscription events, deterministic clock and shutdown stress tests. P1 is not yet accepted.

## P1 scheduling and state subscriptions (second increment)

P1 first increment passed CI run 46435492779 and local Windows Release build/test (9/9, .NET SDK 10.0.401). A short single-source CLI smoke sample at 5b5ef30 recorded peak working set 40.37 MiB, private bytes 10.90 MiB, 14–15 threads and 312–315 handles; this is not a leak test.

Automatic failure retries use exponential backoff capped at the greater of ordinary interval and MaxRetryDelay (default 15 minutes); manual refresh bypasses the delay. A successful subscription observation may advance its next collection to a future quota reset plus a configurable grace period (default 5 seconds). Expired reset timestamps are ignored and failures retain the last successful observation. NextRefreshAt and ConsecutiveFailures expose scheduling state.

IMonitoringChanges.WatchAsync provides initial and subsequent latest-state views via one bounded signal per subscriber. Slow readers coalesce changes and cannot block collection. It is not a durable event stream. Host stop closes subscriptions and cancels queued and active waiters, including when a provider ignores cancellation. The provider itself still must exit cooperatively; no force termination is attempted.

Regression tests cover deterministic scheduling decisions, manual recovery, repeated enable/disable and bounded subscriber behavior. Long-running real-provider stress testing and fake-clock end-to-end timer tests remain necessary before production acceptance.

## P1 runtime acceptance (third increment)

The second increment (384dcc8) passed CI run 46437693125 and the Windows Release regression suite (13/13). New acceptance tests use an injected fake clock to drive actual automatic backoff, quota reset and deadline cancellation; exercise twelve synthetic agent/account sources over 100 manual refresh waves with three consumers per source; and verify that host shutdown cancels waiters and closes subscriptions even when a provider ignores cancellation. A stopped host cannot forcibly terminate arbitrary provider code. These tests are synthetic, not evidence of real provider reliability or long-duration memory stability. P1 acceptance requires green regression tests and separately recorded resource sampling; further real-provider soak testing remains necessary.

## P2 consumption persistence (first increment)

P1 stage baseline fe94bae passed six CI jobs (46439117339), 17 local tests and a 60-second real Codex process discovery smoke run (39.72 MiB peak working set, 11.06 MiB peak private bytes, no errors). This is not a production soak test.

AIMonitoring.Storage implements an opt-in SQLite WAL usage ledger and incremental newline reader. Consumption deltas are agent-scoped; subscription quota is a different domain. A single immediate transaction commits stable event IDs and the cursor revision; conflicting revisions or changed event payloads roll back the batch. Token fields represent additive deltas, cached input and reasoning are optional subsets. The ledger does not persist raw prompts, responses, credentials, or raw log lines. Totals use half-open UTC intervals; an unknown subset remains unknown. No identity is inferred from a current subscription login.

The reader advances only past complete LF/CRLF records, uses byte offsets and bounded batches, and restarts when file identity changes, length shrinks, or the previous 4 KiB anchor changes. The caller must supply stable file identity and provider-defined event IDs that survive replay/rotation. Same-size rewrites outside the anchor are not detectable; this is an append-only contract, not an arbitrary file synchronization engine. A malformed or oversized record fails without advancing; quarantine policy and real Codex identity/cumulative-counter conversion belong to subsequent increments. SQLite operations are synchronous, with a five-second busy timeout. No storage dependency is injected into the existing Host by default. Schema v1 rejects unknown future versions. Tests cover replay, rollback, concurrency, partial records, rotation and cancellation; actual hard-kill recovery and performance benchmarks remain pending.

## P2 storage acceptance (second increment)

The initial SQLite 10.0.0 dependency triggered NU1903 because of a vulnerable native SQLite package. Upgrade to Microsoft.Data.Sqlite 10.0.15 (8785f8f) passed all six CI jobs (46440993096); audits remain enabled.

The incremental reader now scans 64 KiB chunks instead of byte-at-a-time FileStream calls. The maxBatchBytes soft limit is checked at complete record boundaries; one record may exceed the remaining budget, bounded by maxLineBytes. Byte offsets advance only to LF boundaries, including when CRLF crosses chunks. The reader assumes append-only writes during a batch and cannot detect every concurrent in-place mutation. Parser input is valid only for the synchronous invocation.

A standalone Storage.Probe tool uses synthetic data only. It kills a child after the real store inserts a row inside an uncommitted transaction, and after a completed commit, reopens both databases, checks cursor and token consistency and retries idempotently. CI runs it for 10,000 records, with no machine-specific performance gate. Run a larger local sample with `dotnet run --project tools/AIMonitoring.Storage.Probe -c Release -- 100000`. This tests process termination, not power-loss guarantees, disk corruption or real-provider event identity. P2 acceptance awaits these results.

## P3 Codex ingestion (first increment)

P2 acceptance CI 46442011653 passed across all six jobs; local Desktop Commander validation was unavailable. The storage schema migrates v1 to v2 with an optional parser_state column, atomically committed with events and cursor. Stateful parsers are reconstructed from the last committed state and reset on file incarnation changes. Never include raw prompts, responses or credentials in parser state.

AIMonitoring.Agents.Codex adapts the replay and model-context logic of AgentIsland-Csharp at commit 67e8d334f99fdf762e77c1782fb5b59ec4a0187c (MIT; root LICENSE). It consumes last_token_usage deltas rather than adding cumulative totals, persists model and cumulative replay state, increments an epoch when counters shrink, retains unknown model/subsets, and deduplicates exact active/archive rollout copies by session and cumulative pair/epoch. Legacy lines lacking totals use a raw-record hash; semantic replays with different timestamps and forks with inherited history are not yet resolved. Missing metadata or malformed lines fail without advancing; oversized lines and missing last-usage data need real-fixture evaluation. File creation time and anchor checks are best-effort identity, not reliable OS file IDs. Scanner is opt-in, processes both sessions and archived_sessions, reports failed/deferred files, and only returns aggregate counts. It does not yet implement a long-running Host source or session activity inference. Real local logs are never uploaded. Next: validate actual rollout format, handle large non-token records, integrate scheduled source and session activity with bounded discovery.

## P3 scheduled Codex sources (second increment)

Local Windows baseline d81aba2: zero build errors/warnings, 32/32 tests, 100,000 synthetic records imported in 3.718s and replay deduplicated 100,001 records. Both crash cases passed. A real local Codex scan processed four files, 5,064 lines and 510 usage events without failures; an unchanged repeat read zero lines and inserted zero events. Temporary validation data was removed. Personal token totals are intentionally not recorded in the public repository. P2 stage baseline accepted.

CodexSessionSource polls recent interactive rollout metadata and a bounded 1 MiB tail (10 seconds); CodexConsumptionSource independently imports active/archived logs (60 seconds, four batches per file) and reports persisted all-time totals, not quota. Source keys are distinct: the consumption subject stays unchanged for ledger compatibility; session subject appends /sessions. The session source includes process discovery without inferring which process owns which session. Recent explicit completion can be NeedsUser; interrupted/old completed turns are Idle; recent open turns are Working; old or missing evidence is Unknown. This is a transcript heuristic, not direct live-process truth. Archived, subagent and automation logs are excluded from interactive session display, not consumption accounting. Coverage reports discovered/failed/deferred file counts; session discovery reads only the latest 120 files. Complete corrupt tail lines produce Unknown; incomplete trailing lines are ignored. No raw text is emitted; session snapshots do expose session IDs and project paths locally. Enumeration still traverses the entire tree, and global consumption scan budgeting/fairness and large-log fixture coverage remain pending. CLI watch-codex opts into both sources; existing watch remains process-only.

## P3 consumption reports (third increment)

74fc96e passed CI 46445384772 and local 36/36 tests. A real dual-source CLI smoke run successfully collected both observations, four sessions and two processes, no failed/deferred files or stderr. A single resource sample measured 64.14 MiB working set and 38.79 MiB private bytes; this is not a soak test.

IConsumptionQueryReader adds complete, bounded grouped reports by UTC day, model and session, with exact half-open UTC boundaries and optional model/session filters. A single SQL statement provides a consistent read snapshot; groups exceeding the limit cause an explicit error, never a truncated total. Missing model and token subsets remain null. No schema migration needed. Date grouping is UTC only, not local timezone/DST.

ConsumptionPricing estimates API-equivalent costs from an explicit caller-provided currency and exact-model rate table using decimal arithmetic. It never fetches or guesses prices and does not represent subscription charges. Cached input is a subset; reasoning is already included in output. Unknown cache metadata with unequal input rates leaves the entire mixed bucket unpriced, conservatively; equal rates need no cache split. Missing prices or models produce incomplete estimates, with coverage counters. Rates are uniform over the requested interval; historical rate schedules, tiered pricing and cost allocation are not implemented. CLI codex-report supports six groupings, optional price JSON, and explicit UTC dates.

## P3 bounded ingestion (fourth increment)

The report baseline 6f77f67 passed all six CI jobs (46446596382) and 40 local tests. Scheduled consumption now uses a global budget of 64 attempted batches and a soft five-second ingestion budget, with at most four batches per file. Unchanged/failed files consume attempts; deferred files include unvisited and not-yet-drained inputs. A round-robin continuation (stable stream hash) rotates after the last attempted file so a large or broken historical rollout does not indefinitely starve others. The continuation is in-memory scheduling state; committed byte checkpoints remain durable. One-shot codex-scan retains its previous exhaustive behavior with a per-file limit. The time budget excludes discovery, aggregate SQL query and a currently executing batch, so it is not a hard end-to-end deadline. Discovery still enumerates and sorts all candidates; very large directory trees need a future indexed discovery strategy. On restart the traversal starts from the beginning but persisted cursors prevent recounting. Linked rollout roots are rejected; descendant links are skipped. Tests cover one-batch fairness, bad files and deleted continuation boundaries. Real session-state inference, legacy/fork deduplication and long-duration soak tests remain limitations.

## P4 Codex subscription quota (first increment)

P3 bounded-ingestion commit 72a157d passed all six CI jobs (46447693366). Final local report reconciliation is not yet confirmed. P4 adds AIMonitoring.Subscriptions.Codex, using Codex app-server stdio protocol (https://github.com/openai/codex/tree/main/codex-rs/app-server) instead of extracting bearer tokens from auth.json. The opt-in executable must be a trusted absolute native CLI path, with an explicit existing Codex home. The adapter sends only initialize, initialized and account/rateLimits/read; it does not start a turn, login, switch accounts, redeem credits, or expose raw RPC payloads. Codex itself controls authentication and may perform its normal internal maintenance. A new child per read is terminated after the bounded read, so startup cost and compatibility require real-machine tests. This is a Codex protocol integration, not a guaranteed stable public billing API.

Parse actual reported durations, percent (0–100), Unix reset times, optional multiple metered buckets, credits and reset-credit count. A weekly primary without secondary is valid; missing fields are not zero. Credit balance is unitless, not currency. The backend accountId when present is hashed into a pseudonymous account key. Fixed-account Source rejects missing or mismatched identity rather than attributing quota to the wrong account; old app-server versions can only be viewed through an unbound one-shot preview. No account discovery or automatic switch. Multiple accounts require separate caller-managed authorized Codex homes; identity is backend account/workspace-level, not inferred from the machine or local transcript. Existing runtime handles reset-edge scheduling and last-good snapshots. Fixtures validate parsing, bucket deduplication and account isolation; live app-server compatibility and process lifecycle tests remain pending.

## P4 lifecycle and account isolation (second increment)

The first P4 increment fcf8331 passed all six CI jobs (46462482832), 50 local tests, and an authorized real Codex Desktop app-server quota read with a bound account, two quota windows, credits and reset-credit count. P3 real report reconciliation succeeded for all six groupings; P3 stage baseline accepted. No personal quota values or account keys are recorded in this repository.

The quota client now sanitizes malformed JSON errors and bounds cleanup waits. It terminates only the child process tree launched for its own request. Cleanup failures are reported rather than silently succeeding. A standalone cross-platform Quota.Probe launches a synthetic app-server using the native apphost and checks exact RPC sequence, noisy stderr, unrelated notifications, RPC errors, malformed/oversized messages, EOF, timeout, cancellation and child exit. It never contacts the real service. A runtime regression test verifies that mismatched account responses and transient failures retain the correct account's previous observation and recovery resets backoff. A fresh child per request remains the default; it avoids idle process overhead but actual startup latency, repeated live polling, descendants surviving parent exit and long-duration resource use need validation. Account histories and management are still pending.

## P4 subscription history and account configuration (third increment)

ff1424b passed six CI jobs (46467682552), 51 local tests and the lifecycle probe. Two real quota reads took 4.54s and 2.69s including CLI startup, matched account identity, and left the same two preexisting Codex processes. This is not a long-duration soak or proof of descendant cleanup for arbitrary processes. Retain one child per poll for now.

ISubscriptionHistoryStore uses a dedicated SQLite file (application_id AIQH, schema v1, WAL). Successful identity-bound samples are stored as normalized observation JSON, never raw RPC data, with account/time keys; same timestamp and identical payload is idempotent, conflicting payload fails. History queries use bounded ascending keyset pages and half-open UTC intervals. Pages are separate read snapshots, not an immutable export under concurrent writes. No quota percentage is converted into token counts or a guessed reset event. History is sampled, not a billing ledger. No automatic retention/deletion yet. RecordedSubscriptionSource writes after provider identity validation and before publication; failure is surfaced to the runtime, which retains the previous observation. A commit racing disable may remain in history even if the snapshot is suppressed. A separate database avoids migrating or modifying the consumption schema. Config is explicit local JSON with account key, absolute executable/home, enabled and interval; unknown properties, duplicate keys and normalized duplicate home paths are rejected. Symlink aliases are not resolved. Disabled entries are not registered; startup-only configuration requires host rebuild to change registered accounts. No credential acquisition or switching; user must authorize each home. CLI watch-accounts registers the enabled sources and stores history; quota-history streams NDJSON. Real multi-account and long-term polling tests still pending.

## P4 acceptance hardening (fourth increment)

b3e7e52 passed all six CI jobs (46468562762), 55 local tests and two independent real configured-host starts; the quota history reopened with one then two samples, both with two windows, no stderr or newly remaining Codex processes. Temporary files were cleaned. The consumption database now uses application_id AICL while retaining schema v2 and adopting earlier unmarked v1/v2 files after checking expected columns. Wrong database types are rejected before migration; empty unmarked files are initialized only when no user objects exist. Local account config filenames are ignored by Git. A synthetic eight-account, 20-wave refresh test exercises concurrent SQLite history and alternating account mismatch/recovery; it is not a real multi-account or long-duration soak. P4 acceptance requires successful tests; config remains startup-only and caller-managed, history retention remains manual. No claims of complete production readiness.

## P5 provider migration scope

P4 stage baseline 685f0c9 passed 58 Windows tests, the quota lifecycle probe and all six CI jobs (46469135514). Real multi-account and long-duration production validation remain open.

Migration order: P5.1 Claude Code (local sessions, token consumption, subscription quotas); P5.2 Antigravity (local activity and model quotas); P5.3 Grok (local activity and subscription quotas); P5.4 DeepSeek (API balance and local monitoring where supported). Cursor is explicitly excluded from AIMonitoring's migration scope. Reuse shared runtime, storage and history contracts; validate each provider independently. The original AgentIsland repository remains unchanged.

## P5.1 Claude local consumption (first increment)

Extracted the previously tested Codex discovery, bounded batching and round-robin logic into Storage.IncrementalLogScanner. The Codex facade retains its API and stream identity algorithm. Claude provider reuses that scanner over projects/**/*.jsonl, including subagents, and the same SQLite ledger and query contracts, with provider-isolated keys. Claude input is normalized to input_tokens + cache_creation_input_tokens + cache_read_input_tokens (missing optional cache fields treated as zero, consistent with the prior AgentIsland parser); cached input is the cache-read subset. Cache creation is included in total input but not yet independently retained; Claude API-equivalent pricing is explicitly rejected until the ledger can distinguish cache-write prices. Reasoning is unknown. Synthetic rows are excluded. Message ID is preferred over request ID, UUID, then exact-line hash. Immutable ledger rejects changed payloads for repeated IDs (including timestamp or session differences); streaming revisions, copied/forked rows with altered metadata, and missing cache data need actual fixture evaluation. No raw transcript content is retained. A conflict fails the batch and counts the file as failed, not silently accepted. This increment implements consumption only, not session activity or subscription auth. CLI claude-scan, watch-claude (consumption-only), claude-report. Real Claude logs and actual installation not yet verified.

## P5.1 Claude replay compatibility (second increment)

6ee8fbd passed 62 Windows tests and all six CI jobs (46470064396), but a real local import failed for every discovered file. Metadata-only diagnostics showed repeated assistant message IDs with differing transcript timestamps, while the sampled usage/session values matched. The ledger now exposes explicit per-event ReplayTimestampPolicy (Exact by default, KeepFirstAccepted opt-in). Claude opts in only for provider message/request IDs; UUID/raw fallback remains exact. Duplicate comparisons still require the same session, model and every stored token field. No schema change; the first committed timestamp stays immutable, so day attribution for a repeated response spanning midnight depends on ingestion order. Conflicting usage/session/model still fails the batch. This does not implement correction of streaming token revisions. Regression tests exercise changed timestamps across restart/batches and unchanged strict Codex behavior. Real scan rerun required.

## P5.1 Linux incremental identity fix

43b9fa3 CI (46470748611) passed Windows/macOS but failed both Linux variants: the replay test expected one duplicate after append and observed three, consistent with a full-file reread. Linux creation-time APIs may return a mutable fallback timestamp on filesystems lacking birth time. The shared scanner uses stable logical relative-path identity on Linux plus existing length/anchor checks, retaining the previous creation-time hint on Windows/macOS. Existing Linux cursors may replay once after this change; durable event identities prevent recounting. Path/anchor is not a true inode identity: replacement preserving the checkpoint's anchor and length may not be detected. Regression test checks exactly one newly appended line after modification time changes. Real Claude import and next CI still require verification.
