# Explicit Windows user-level install. Never overwrites a user-supplied statusLine.
param([string]$ClaudeHome)
$ErrorActionPreference = 'Stop'
if (-not $ClaudeHome) { $ClaudeHome = if ($env:CLAUDE_CONFIG_DIR) { $env:CLAUDE_CONFIG_DIR } else { Join-Path $HOME '.claude' } }
$ClaudeHome = [IO.Path]::GetFullPath($ClaudeHome)
if (-not (Test-Path -LiteralPath $ClaudeHome -PathType Container)) { throw 'Claude home does not exist. Install and log in to Claude Code first.' }
$settingsPath = Join-Path $ClaudeHome 'settings.json'
$scriptPath = Join-Path $ClaudeHome 'aimonitoring-statusline.ps1'
$source = Join-Path $PSScriptRoot 'ClaudeStatuslineCapture.ps1'
if ($scriptPath.IndexOfAny([char[]]'$%!&^|<>`') -ge 0) { throw 'Unsupported script path.' }
if ($scriptPath -match '["\r\n]') { throw 'Unsupported script path.' }
$command = 'powershell.exe -NoProfile -NonInteractive -File "' + $scriptPath.Replace('\','/') + '"'
$exists = Test-Path -LiteralPath $settingsPath -PathType Leaf
$original = if ($exists) { [IO.File]::ReadAllText($settingsPath) } else { '{}' }
$settings = $original | ConvertFrom-Json
if ($null -eq $settings -or $settings -isnot [pscustomobject]) { throw 'Expected a JSON settings object.' }
$existing = $settings.PSObject.Properties['statusLine']
if ($null -ne $existing) {
    if ($existing.Value.type -eq 'command' -and $existing.Value.command -eq $command) {
        if (-not (Test-Path -LiteralPath $scriptPath)) {
            [IO.File]::Copy($source,$scriptPath,$false)
            Write-Output 'Missing AIMonitoring statusline script restored.'
            return
        }
        Write-Output 'AIMonitoring statusline already installed. No changes made.'
        return
    }
    throw 'Existing statusLine preserved. Integrate the capture script manually with your current statusline.'
}
if (Test-Path -LiteralPath $scriptPath) { throw 'Existing capture script preserved; inspect before reinstalling.' }
$settings | Add-Member -MemberType NoteProperty -Name statusLine -Value ([ordered]@{type='command';command=$command})
$settingsJson = $settings | ConvertTo-Json -Depth 100
$temp = Join-Path $ClaudeHome ('.aimonitoring-settings-'+[guid]::NewGuid().ToString('N')+'.tmp')
$installed = $false
try {
    [IO.File]::WriteAllText($temp,$settingsJson,[Text.UTF8Encoding]::new($false))
    [IO.File]::Copy($source,$scriptPath,$false)
    $installed = $true
    if ($exists) {
        if ([IO.File]::ReadAllText($settingsPath) -cne $original) { throw 'Claude settings changed during install; retry.' }
        $backup = $settingsPath+'.aimonitoring-'+[guid]::NewGuid().ToString('N')+'.bak'
        [IO.File]::Replace($temp,$settingsPath,$backup)
        Write-Output 'Original settings backed up.'
    } else { [IO.File]::Move($temp,$settingsPath) }
    $installed = $false
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force }
    if ($installed -and (Test-Path -LiteralPath $scriptPath)) { Remove-Item -LiteralPath $scriptPath -Force }
}
Write-Output 'Installed Claude statusline. Restart Claude Code and AIMonitoring. Quota appears after a normal subscription API response.'
