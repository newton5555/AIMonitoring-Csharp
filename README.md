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
