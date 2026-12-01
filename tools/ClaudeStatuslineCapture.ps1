# Installed by Install-ClaudeStatusline.ps1. Read Claude Code's documented stdin JSON.
# Persist only normalized rate-limit windows, never the raw payload.
$ErrorActionPreference = 'Stop'
try {
    $raw = [Console]::In.ReadToEnd()
    if ($raw.Length -gt 1048576) { throw 'Oversized statusline input' }
    $payload = $raw | ConvertFrom-Json -ErrorAction Stop
    $windows = [ordered]@{}
    $labels = @()
    foreach ($name in @('five_hour','seven_day')) {
        $window = $payload.rate_limits.$name
        if ($null -eq $window) { continue }
        $out = [ordered]@{}
        $percent = $window.used_percentage
        if ($null -ne $percent -and ($percent -is [int] -or $percent -is [long] -or $percent -is [double] -or $percent -is [decimal])) {
            $value = [double]$percent
            if (-not [double]::IsNaN($value) -and -not [double]::IsInfinity($value) -and $value -ge 0 -and $value -le 100) {
                $out.used_percentage = $value
                $label = if ($name -eq 'five_hour') { '5h' } else { '7d' }
                $labels += ('{0}: {1:0.0}% used' -f $label,$value)
            }
        }
        $reset = $window.resets_at
        if ($null -ne $reset -and ($reset -is [int] -or $reset -is [long]) -and $reset -ge 0 -and $reset -le 253402300799) {
            $out.resets_at = [long]$reset
        }
        if ($out.Count -gt 0) { $windows[$name] = $out }
    }
    $capture = [ordered]@{version=1;captured_at=[DateTimeOffset]::UtcNow.ToString('o');rate_limits=$windows}
    $path = Join-Path $PSScriptRoot 'aimonitoring-quota.json'
    $temp = Join-Path $PSScriptRoot ('.aimonitoring-statusline-'+[guid]::NewGuid().ToString('N')+'.tmp')
    try {
        [IO.File]::WriteAllText($temp,($capture | ConvertTo-Json -Depth 8 -Compress),[Text.UTF8Encoding]::new($false))
        for ($i=0; $i -lt 3; $i++) {
            try {
                if ([IO.File]::Exists($path)) { [IO.File]::Replace($temp,$path,[NullString]::Value) }
                else { [IO.File]::Move($temp,$path) }
                break
            } catch [IO.IOException] { if ($i -eq 2) { throw }; Start-Sleep -Milliseconds 30 }
        }
    } finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
    if ($labels.Count) { [Console]::WriteLine(($labels -join ' | ')) }
    else { [Console]::WriteLine('Claude quota unavailable') }
} catch { [Console]::WriteLine('Claude quota capture unavailable'); exit 1 }
