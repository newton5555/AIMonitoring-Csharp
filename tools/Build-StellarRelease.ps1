param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Compiler = 'ISCC.exe',
    [switch]$Portable
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $out) { throw "Choose a fresh output directory: $out" }
$stage = Join-Path ([IO.Path]::GetTempPath()) ('stellar-release-' + [guid]::NewGuid())
$hostDir = Join-Path $stage 'Host'
$trayDir = Join-Path $stage 'Tray'
$wallpaper = Join-Path $stage 'Wallpaper'
$null = New-Item -ItemType Directory -Path $stage
try {
    $assembled = Join-Path $stage 'release'
    $null = New-Item -ItemType Directory -Path $assembled
    if ($Portable) {
        $bundle = Join-Path $stage "STELLAR-$version-Windows-x64"
        & (Join-Path $PSScriptRoot 'Build-StellarPortable.ps1') -OutputDirectory $bundle | Out-Null
        Compress-Archive -LiteralPath $bundle -DestinationPath (Join-Path $assembled "STELLAR-$version-Windows-x64.zip")
        & (Join-Path $PSScriptRoot 'Test-StellarWallpaperPackage.ps1') `
            -Path (Join-Path $assembled "STELLAR-$version-Windows-x64.zip") -Kind Workshop `
            -Prefix "STELLAR-$version-Windows-x64/Wallpaper/"
        $wallpaper = Join-Path $bundle 'Wallpaper'
    } else {
        $iscc = (Get-Command $Compiler -CommandType Application).Source
        & (Join-Path $PSScriptRoot 'Build-StellarWorkshop.ps1') -OutputDirectory $wallpaper | Out-Null
        dotnet publish (Join-Path $root 'src/AIMonitoring.Service') -c Release -r win-x64 --self-contained true -o $hostDir -p:DebugType=None -p:DebugSymbols=false
        if ($LASTEXITCODE -ne 0) { throw 'Self-contained Host publish failed.' }
        dotnet publish (Join-Path $root 'src/AIMonitoring.Tray') -c Release -r win-x64 --self-contained true -o $trayDir -p:DebugType=None -p:DebugSymbols=false
        if ($LASTEXITCODE -ne 0) { throw 'Self-contained Tray publish failed.' }
        Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination $hostDir
        & $iscc /Qp "/DReleaseVersion=$version" "/DReleaseDir=$assembled" "/DHostDir=$hostDir" "/DTrayDir=$trayDir" "/DWallpaperDir=$wallpaper" (Join-Path $PSScriptRoot 'StellarHost.iss')
        if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
    }
    Compress-Archive -Path "$wallpaper/*" -DestinationPath (Join-Path $assembled "STELLAR-$version-Workshop.zip")
    & (Join-Path $PSScriptRoot 'Test-StellarWallpaperPackage.ps1') `
        -Path (Join-Path $assembled "STELLAR-$version-Workshop.zip") -Kind Workshop
    & (Join-Path $PSScriptRoot 'Build-StellarLively.ps1') -OutputPath (Join-Path $assembled "STELLAR-$version-Lively.zip") | Out-Null
    $publishedHost = if ($Portable) { Join-Path $bundle 'Host' } else { $hostDir }
    & (Join-Path $PSScriptRoot 'Test-StellarHostAssets.ps1') -HostDirectory $publishedHost
    $checksums = Get-ChildItem -LiteralPath $assembled -File | Sort-Object Name | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant() + '  ' + $_.Name
    }
    [IO.File]::WriteAllLines((Join-Path $assembled 'SHA256SUMS.txt'), [string[]]$checksums)
    $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $out)
    Move-Item -LiteralPath $assembled -Destination $out
    Write-Output $out
}
finally {
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\','/')
    $scratch = (Resolve-Path -LiteralPath $stage).Path
    if ((Split-Path -Parent $scratch) -eq $tempRoot -and (Split-Path -Leaf $scratch) -match '^stellar-release-[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
