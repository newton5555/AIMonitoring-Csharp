# STELLAR — Agent Constellation (1–6 Stars + Launch Dock)

Zero-dependency 4K WebGL2/GLSL dynamic wallpaper for Wallpaper Engine.

## Backend Bridge Contract (for Local C# Bridge Agents)
1. **Telemetry Snapshot / SSE**: Push normalized JSON to `window.STELLAR_BRIDGE.applySnapshot(payload)` (supports up to 6 agents; unknown values MUST be `null`, never `0`).
2. **Program Launch Endpoint**: Wire `window.STELLAR_BRIDGE.setLaunchHandler(agentId => fetch('http://127.0.0.1:<port>/api/stellar/launch', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ agentId }) }))` so clicking the dock launch badge (`↗`) or double-clicking an agent icon launches the whitelisted local agent program.
