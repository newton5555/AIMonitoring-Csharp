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

P0 does not claim real provider integration, durable storage, or production-grade resource measurements. The new regression suite must pass CI before marking P0 accepted.
