param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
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
        "STELLAR $version - Windows x64 portable release",
        '',
        'Requires .NET 10 Desktop Runtime (x64) AND ASP.NET Core Runtime (x64).',
        'https://dotnet.microsoft.com/download/dotnet/10.0',
        '',
        '1. Extract the whole ZIP before running Start-STELLAR.cmd.',
        '2. Wallpaper Engine 2.9: apply the matching Workshop project and enable local auto-connect in both settings.',
        '   For manual pairing use Open from URL with http://127.0.0.1:18765/wallpaper/#we=1 for live data.',
        '   Workshop and Wallpaper\index.html support offline demo mode.',
        "   For Lively import STELLAR-$version-Lively.zip directly.",
        '3. For live monitoring, open the tray connection settings and get a pairing code if required.',
        '   The wallpaper can show clearly labeled sample data before the Host is started.',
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
    $scratch = (Resolve-Path -LiteralPath $stage -ErrorAction SilentlyContinue).Path
    if ($scratch -and (Split-Path -Parent $scratch) -eq (Resolve-Path -LiteralPath $parent).Path -and
        (Split-Path -Leaf $scratch) -match '^\.stellar-portable-[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
