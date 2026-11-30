# Two-agent alpha acceptance

## Scope and verdict

The initial agent scope is Codex and Claude Code. Cursor is excluded; other agent providers are deferred. Subscription providers remain independent.

**Verdict: the two-agent local backend and SDK alpha functional acceptance passed.** This is not a production-readiness certification.

- Tested code baseline: `79597fcaa593f241f6964e2582a8269817755530`
- Package version: `0.1.0-alpha.2`
- [Final CI](https://github.com/newton5555/AIMonitoring-Csharp/actions/runs/46476229371): six successful OS/SDK combinations (Windows, Linux, macOS; .NET 10 and 11 SDKs).
- Windows Release build: zero warnings/errors; 82/82 tests passed.
- Final regression includes three additional successful repetitions of the subscription history concurrency test.
- Eleven NuGet packages built locally; independent package consumer and .NET 8 JSONL consumer passed. Public NuGet publication was not performed.

## Evidence

| Check | Result |
| --- | --- |
| Codex real historical import | 4 files, 5,064 complete lines, 510 unique events; no failures |
| Claude Code real historical import | 22 files, 65,552 complete lines, 5,035 unique events, 10,434 duplicate events; no failures |
| Unchanged replay | Both providers read zero new lines and inserted zero events |
| Consumption queries | 12/12 provider/grouping reconciliations passed |
| Claude cache lifetime | All 5,035 imported events had sufficient cache lifetime data for the synthetic rate-table test; no real billing assertion |
| Combined agent monitoring | 130.42 s, 31 valid frames, 0 malformed frames; four sources successful; both backlogs drained |
| Combined agent resource sample | Peak sampled working set 103.4 MiB, peak private memory 73.5 MiB, total CPU time 5.17 s, zero stderr |
| SQLite durability probe | Synthetic 10,000-event ingest and process-kill rollback/replay checks passed |
| Codex subscription | Real account-bound read and history persistence validated; simulated eight-account history regression passed |
| Claude subscription | Passive statusline capture, stale detection and sanitization verified with fixtures; live account-bound verification remains open |
| AgentIsland integration | Actual .NET 8 Core types consumed the sidecar protocol; local smoke and [downstream CI](https://github.com/newton5555/AgentIsland-Csharp/actions/runs/46476009302) passed |

The resource sample used the combined host at `faa319b`; real V4 import/replay and grouped reconciliation used `b10e28e`. The final baseline adds subscription write serialization and independent shutdown cancellation. The original failed Windows concurrency test was not removed: it passed in final CI and repeated local runs.

Downstream integration is isolated on [aimonitoring-integration](https://github.com/newton5555/AgentIsland-Csharp/tree/aimonitoring-integration), commit `536ea4bc19e4fc9423a2e0a488c2a386a9f26ae7`. AgentIsland main and its existing WPF UI were not changed.

## Remaining production gates

- Verify real Claude subscription statusline capture with an authorized account; passive statusline data is not treated as verified account-bound history.
- Exercise long-duration, high-volume and real multi-account workloads, including provider format drift and power-loss scenarios.
- Complete AgentIsland production UI cutover, including existing navigation, reminders, lifecycle supervision and consumption display semantics.
- Review public package IDs, release metadata and publishing authorization before uploading to NuGet.org.
- Add other agent or subscription providers only when separately scoped.

No personal account identifiers, raw transcript content, or real token totals are included in this report.
