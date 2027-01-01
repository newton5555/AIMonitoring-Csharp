param(
    [Parameter(Mandatory = $true)]
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)

# Require a fresh directory so stale files cannot enter the Workshop upload.
if (Test-Path -LiteralPath $output) {
    throw "Choose a fresh output directory: $output"
}

. (Join-Path $PSScriptRoot 'StellarWallpaperAssets.ps1')
$null = New-Item -Path $output -ItemType Directory
Write-StellarAssets Workshop $output

& (Join-Path $PSScriptRoot 'Test-StellarWallpaperPackage.ps1') -Path $output -Kind Workshop
Write-Output $output
