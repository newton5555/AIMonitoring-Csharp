# Qoder monitoring

Integration developed on feat/qoder-integration from main baseline e8ae5e7. The old feat/qoder-monitoring branch was a reference, not merged as a whole. See [QODER_INTEGRATION_PLAN.md](QODER_INTEGRATION_PLAN.md) for review findings, verification and release gates.

## Enable and authenticate

Both Global and CN editions are supported. In the Windows tray, open Agent 监控设置, select Qoder Global or CN, and save to restart the Host with the selected edition. The per-user qoder-edition preference is separate from the base config. Only one edition is monitored at a time. Global uses .qoder and qodercli; CN uses .qoder-cn and qoderclicn. Legacy automatic discovery selects a single Global home only when agents.qoderHome was not specified; explicit null disables legacy discovery. Explicit SDK configuration can select agents.qoderEdition ("global" or "cn"), agents.qoderHome, qoderCurrentExecutable, qoderAutoDiscover and qoderDesktopLogsRoot. The explicit tray preference takes precedence during normal automatic Host startup. CLI availability is independent of local session and credit collection.

AIMonitoring uses the independent CLI already logged in by the user. On Windows the tested paths are %USERPROFILE%/.qoder/bin/qodercli/qodercli.exe and %USERPROFILE%/.qoder-cn/bin/qoderclicn/qoderclicn.exe. PATH and the matching edition local path are also checked. A login must be performed manually in the Qoder CLI; desktop login does not substitute for CLI login. If login expires, log in manually again; the next scheduled query recovers. The Host never launches login, opens a browser for login, reads credentials or uses PAT/private desktop worker authentication.

Native C# stdio JSONL uses --sdk, QODER_AGENT_SDK_DAEMON=1, control_request/control_response, protocol v2, multi_session_v2, qodercli auth and daemon_queries_v1. It queries daemon.get_usage_info every five minutes, then shuts down its owned process. Missing capability is not assumed to mean authentication failure; structured errors distinguish login required/expired where available. No model prompts are sent. SDK quota uses percentage points; desktop logs use fractional ratios. The supported source priority is fresh current-cli, then a fresh matching-edition desktop-global or desktop-cn snapshot (10-minute limit); never combine pools or assume the accounts match. Historical snapshots are marked stale and never used for live star energy.

## Statistics and activity

Local JSONL credits are exact decimals, stored independently in usage.db.qoder-credits (Global) or usage.db.qoder-cn-credits (CN), with request-key deduplication and per-edition cursors. Original credits may be unknown. Billable Credits are local observed usage, not authoritative account deductions; never convert to Tokens. The same local calendar boundaries and consistent batch reads support today, yesterday, last seven calendar days, month, year and a 15-day history. Incomplete initial collection does not establish zero. History API retains existing Token schema for other agents and returns a separate credits representation for Qoder.

Session activity uses bounded tail reads of meaningful JSONL records, ignoring sidechain/subagent files and metadata. Completed turns are Idle, explicit questions/plan approval NeedsUser, recent prompts/tool activity inferred Working, stale or ambiguous/error states Unknown or Idle as appropriate. Ordinary tool permission approval vs actual execution is not distinguishable from JSONL alone; desktop SQLite enrichment is deferred pending real observations. Quota, consumption and activity are independent.

## STELLAR

Select Qoder in any of the four slots. If desktop data expires, open the matching edition’s usage panel, then click 重新读取 in the tray. The Host checks the current main.log and, after rotation, its same-session main.1.log when the new file has no account response. Re-reading preserves the original observation time. Focused stars enlarge and satellites occupy separate positions. Qoder uses its own green palette, credit energy and credit radiation; no fictional weekly/5h reset or collapse on zero paid credits. The same statistics card renders Credits instead of Tokens.

The transparent Qoder mark is a third-party brand asset derived from the installed dark-theme icon. For STELLAR 0.0.3, the maintainer chose to retain the mark as a provider identifier and removed it from the internal release checklist. Ownership remains with Qoder; the mark does not imply affiliation or endorsement. The Host and Workshop remain separately released, with loopback authorization unchanged.

## Reproduce probes

Run dotnet test AIMonitoring.slnx -c Release and node --test wallpaper/stellar/*.test.cjs. The tools/AIMonitoring.Qoder.Probe project supports:
- default: synthetic native daemon scenarios and process cleanup;
- --real / --real-cn: actual current CLI quota for Global / CN, printing only schema/availability flags, not raw account data;
- --local-credits: read-only real transcript collection into a temporary database, printing only aggregate coverage.

Both installed CLI 1.1.104 editions returned v2 and account usage, with included and add-on buckets and overall percentage. Unauthenticated/expired states were tested against a synthetic daemon, not by altering real credentials. Real local scan: 17 files, 80,899 complete lines in two passes, zero final failed/deferred files, three session candidates. No existing Host/config/database was modified by the probe. The CN machine had no transcript JSONL under projects; its desktop database retained messages but no populated turn_credits fields. CN history stays unknown until valid usage records exist. Do not infer historical consumption from account balance or phase logs. User accepted the current integration and deferred further history-source changes. The Debug Host and local Wallpaper Engine project were updated, and the user reported the UI broadly normal. Detailed CEF performance, multi-display/4K, real expired auth and permission-wait transitions remain release validation items.
