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
