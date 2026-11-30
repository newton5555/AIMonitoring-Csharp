# AIMonitoring

UI-independent .NET SDK and runtime for two separate domains: local AI agent activity and consumption, and subscription account quotas and balances.

.NET 10 LTS target; CI also attempts .NET 11 SDK compatibility. Early alpha, not production-ready.

```sh
dotnet test AIMonitoring.slnx -c Release
dotnet run --project src/AIMonitoring.Cli -- watch
```

The CLI currently discovers local Codex processes only. Real transcript ingestion, remote quota integrations, persistent storage and further lifecycle controls remain planned. See [architecture and roadmap](docs/architecture.md).

AgentIsland-Csharp is a downstream consumer, not a dependency.
