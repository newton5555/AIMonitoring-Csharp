param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $out) { throw "Choose a fresh output directory: $out" }
$parent = Split-Path -Parent $out
$null = New-Item -ItemType Directory -Force -Path $parent
$stage = Join-Path $parent ('.stellar-portable-' + [guid]::NewGuid())
$null = New-Item -ItemType Directory -Path $stage
try {
    $hostDir = Join-Path $stage 'Host'
    $trayDir = Join-Path $stage 'Tray'
    $wallpaper = Join-Path $stage 'Wallpaper'
    dotnet publish (Join-Path $root 'src/AIMonitoring.Service') -c Release -r win-x64 --self-contained false -o $hostDir -p:DebugType=None -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw 'Host publish failed.' }
    dotnet publish (Join-Path $root 'src/AIMonitoring.Tray') -c Release -r win-x64 --self-contained false -o $trayDir -p:DebugType=None -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw 'Tray publish failed.' }
    & (Join-Path $PSScriptRoot 'Build-StellarWorkshop.ps1') -OutputDirectory $wallpaper | Out-Null
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination $stage
    @('@echo off','start "" "%~dp0Tray\AIMonitoring.Tray.exe"') | Set-Content -LiteralPath (Join-Path $stage 'Start-STELLAR.cmd') -Encoding ASCII
    @(
        'STELLAR - Windows x64 framework-dependent release',
        '',
        'Requires .NET 10 Desktop Runtime (x64) AND ASP.NET Core Runtime (x64).',
        'https://dotnet.microsoft.com/download/dotnet/10.0',
        '',
        '1. Run Start-STELLAR.cmd or Tray\AIMonitoring.Tray.exe.',
        '2. Import Wallpaper\index.html in Wallpaper Engine.',
        '3. Generate a wallpaper pairing code from the tray if required.',
        '4. Exit the tray before replacing or moving this folder.',
        'Disable sign-in startup before moving; enable it again afterwards.',
        'Data and logs: %LOCALAPPDATA%\AIMonitoring.',
        'Existing pairing and startup settings are not changed by this build.'
    ) | Set-Content -LiteralPath (Join-Path $stage 'README.txt') -Encoding UTF8
    foreach ($file in @('Host/AIMonitoring.Service.exe','Tray/AIMonitoring.Tray.exe','Wallpaper/index.html')) {
        if (!(Test-Path -LiteralPath (Join-Path $stage $file) -PathType Leaf)) { throw "Missing $file" }
    }
    $checksums = Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant() + '  ' + $_.FullName.Substring($stage.Length + 1).Replace('\','/')
    }
    [IO.File]::WriteAllLines((Join-Path $stage 'SHA256SUMS.txt'), [string[]]$checksums)
    Move-Item -LiteralPath $stage -Destination $out
    Write-Output $out
}
finally {
    if ((Test-Path -LiteralPath $stage) -and (Split-Path -Leaf $stage) -match '^\.stellar-portable-[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}