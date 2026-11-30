# AIMonitoring

UI-independent .NET SDK and runtime for two separate domains: local AI agent activity and consumption, and subscription account quotas and balances.

.NET 10 LTS target; CI also attempts .NET 11 SDK compatibility. Early alpha, not production-ready.

```sh
dotnet test AIMonitoring.slnx -c Release
dotnet run --project src/AIMonitoring.Cli -- watch
```

The CLI currently discovers local Codex processes only. Real transcript ingestion, remote quota integrations, persistent storage and further lifecycle controls remain planned. See [architecture and roadmap](docs/architecture.md).

AgentIsland-Csharp is a downstream consumer, not a dependency.

## Codex local consumption (experimental)

```sh
dotnet run --project src/AIMonitoring.Cli -- codex-scan <codex-home> <local-db-path>
````
The opt-in command scans local sessions and archived_sessions and prints aggregate usage only. Repeat to resume from SQLite checkpoints. Nonzero failed/deferred counts mean the import is incomplete. No subscription quota lookup yet.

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
