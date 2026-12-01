# Official AGY statusLine stdin JSON; retain only Gemini quota and plan.
# No raw input, email, session identifier, workspace, or credentials are persisted.
$ErrorActionPreference = 'Stop'
try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw) -or $raw.Length -gt 1048576) { return }
    $state = $raw | ConvertFrom-Json
    if ($state.product -ne 'antigravity') { return }
    $quota = [ordered]@{}
    foreach ($id in @('gemini-weekly','gemini-5h')) {
        $prop = if ($null -ne $state.quota) { $state.quota.PSObject.Properties[$id] } else { $null }
        if ($null -eq $prop -or $null -eq $prop.Value) { continue }
        $bucket = $prop.Value
        if ($bucket.disabled -eq $true) { continue }
        $fraction = $bucket.remaining_fraction
        if ($fraction -isnot [ValueType] -or $fraction -is [bool]) { continue }
        $fraction = [double]$fraction
        if ([double]::IsNaN($fraction) -or [double]::IsInfinity($fraction) -or $fraction -lt 0 -or $fraction -gt 1) { continue }
        $row = [ordered]@{ remaining_fraction = $fraction }
        $reset = [DateTimeOffset]::MinValue
        if ($bucket.reset_time -is [string] -and [DateTimeOffset]::TryParse($bucket.reset_time,[ref]$reset)) {
            $row.reset_time = $reset.ToUniversalTime().ToString('o')
        }
        $quota[$id] = $row
    }
    # Initializing/authenticating snapshots lack authoritative quota.
    # Do not publish old quota as current for a different or unready login.
    if ($state.agent_state -in @('authenticating','initializing','error')) { $quota = [ordered]@{} }
    $plan = if ($state.plan_tier -is [string] -and $state.plan_tier.Length -le 100 -and $state.plan_tier -notmatch '[@\x00-\x1f]') { $state.plan_tier } else { $null }
    $path = Join-Path $PSScriptRoot 'aimonitoring-gemini-quota.json'
    $temp = Join-Path $PSScriptRoot ('.aimonitoring-quota-'+[guid]::NewGuid().ToString('N')+'.tmp')
    $data = [ordered]@{version=1;captured_at=[DateTimeOffset]::UtcNow.ToString('o');plan_tier=$plan;quota=$quota}
    try {
        [IO.File]::WriteAllText($temp,($data | ConvertTo-Json -Depth 6 -Compress),[Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($path)) {
            # .NET Framework PowerShell marshals null strings to empty paths.
            $backup = $temp + '.bak'
            try { [IO.File]::Replace($temp,$path,$backup) }
            finally { if ([IO.File]::Exists($backup)) { [IO.File]::Delete($backup) } }
        } else { [IO.File]::Move($temp,$path) }
    } finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
    # Stack with the built-in bar; no duplicate quota text.
} catch {
    # A failed capture must not break the user's interactive status line.
}
