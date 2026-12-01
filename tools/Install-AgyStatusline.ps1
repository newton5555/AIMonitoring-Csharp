# Explicit, reversible user-level installation; preserve any custom statusLine.
param([string]$AgyHome)
$ErrorActionPreference = 'Stop'
if (-not $AgyHome) { $AgyHome = Join-Path $HOME '.gemini/antigravity-cli' }
$AgyHome = [IO.Path]::GetFullPath($AgyHome)
if (-not (Test-Path -LiteralPath $AgyHome -PathType Container)) { throw 'AGY home not found.' }
$settingsPath = Join-Path $AgyHome 'settings.json'
$scriptPath = Join-Path $AgyHome 'aimonitoring-statusline.ps1'
$source = Join-Path $PSScriptRoot 'AgyStatuslineCapture.ps1'
if ($scriptPath -match '["\r\n]') { throw 'Unsupported script path.' }
# AGY's Windows command tokenizer retains literal quotes in -File arguments.
if ($scriptPath -match '\s') { throw 'AGY statusline requires an absolute capture script path without whitespace.' }
$command = 'powershell.exe -NoProfile -NonInteractive -File ' + $scriptPath.Replace('\','/')
$legacyCommand = 'powershell.exe -NoProfile -NonInteractive -File "' + $scriptPath.Replace('\','/') + '"'
$exists = Test-Path -LiteralPath $settingsPath -PathType Leaf
$original = if ($exists) { [IO.File]::ReadAllText($settingsPath) } else { '{}' }
$settings = $original | ConvertFrom-Json
if ($null -eq $settings -or $settings -isnot [pscustomobject]) { throw 'Expected a JSON settings object.' }
$existing = $settings.PSObject.Properties['statusLine']
if ($null -ne $existing) {
    if ($existing.Value.type -eq 'command' -and $existing.Value.command -eq $command -and (Test-Path -LiteralPath $scriptPath -PathType Leaf)) {
        Write-Output 'AIMonitoring AGY statusline already installed.'; return
    }
    if ($existing.Value.type -eq 'command' -and $existing.Value.command -eq $legacyCommand -and (Test-Path -LiteralPath $scriptPath -PathType Leaf)) {
        $existing.Value.command = $command
        $temp = Join-Path $AgyHome ('.aimonitoring-settings-'+[guid]::NewGuid().ToString('N')+'.tmp')
        try {
            [IO.File]::WriteAllText($temp,($settings | ConvertTo-Json -Depth 100),[Text.UTF8Encoding]::new($false))
            if ([IO.File]::ReadAllText($settingsPath) -cne $original) { throw 'AGY settings changed during repair; retry.' }
            $backup = $settingsPath+'.aimonitoring-'+[guid]::NewGuid().ToString('N')+'.bak'
            [IO.File]::Replace($temp,$settingsPath,$backup)
            Write-Output 'Repaired AIMonitoring AGY statusline Windows path quoting. Original settings backed up.'
        } finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force } }
        return
    }
    throw 'Existing AGY statusLine preserved. Integrate the script manually.'
}
if (Test-Path -LiteralPath $scriptPath) { throw 'Existing capture script preserved.' }
$settings | Add-Member -MemberType NoteProperty -Name statusLine -Value ([ordered]@{type='command';command=$command;enabled=$true;stack_with_default=$true})
$temp = Join-Path $AgyHome ('.aimonitoring-settings-'+[guid]::NewGuid().ToString('N')+'.tmp')
$installed = $false
try {
    [IO.File]::WriteAllText($temp,($settings | ConvertTo-Json -Depth 100),[Text.UTF8Encoding]::new($false))
    [IO.File]::Copy($source,$scriptPath,$false)
    $installed = $true
    if ($exists) {
        if ([IO.File]::ReadAllText($settingsPath) -cne $original) { throw 'AGY settings changed during install; retry.' }
        $backup = $settingsPath+'.aimonitoring-'+[guid]::NewGuid().ToString('N')+'.bak'
        [IO.File]::Replace($temp,$settingsPath,$backup)
        Write-Output 'Original AGY settings backed up.'
    } else { [IO.File]::Move($temp,$settingsPath) }
    $installed = $false
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force }
    if ($installed -and (Test-Path -LiteralPath $scriptPath)) { Remove-Item -LiteralPath $scriptPath -Force }
}
Write-Output 'Installed AGY statusline. New CLI sessions will publish Gemini quota.'
