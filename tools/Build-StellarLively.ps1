param(
    [Parameter(Mandatory = $true)]
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)

if ([IO.Path]::GetExtension($output) -ne '.zip') {
    throw "Lively packages must use a .zip extension: $output"
}

# Require a fresh path so a previous test zip cannot be reused by mistake.
if (Test-Path -LiteralPath $output) {
    throw "Choose a fresh output path: $output"
}

. (Join-Path $PSScriptRoot 'StellarWallpaperAssets.ps1')
$parent = Split-Path -Parent $output
if ($parent) { $null = New-Item -ItemType Directory -Force -Path $parent }
$stage = Join-Path ([IO.Path]::GetTempPath()) ('stellar-lively-' + [guid]::NewGuid())
$null = New-Item -ItemType Directory -Path $stage
try {
    Write-StellarAssets Lively $stage
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $output -CompressionLevel Optimal
}
finally {
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\','/')
    $scratch = (Resolve-Path -LiteralPath $stage -ErrorAction SilentlyContinue).Path
    if ($scratch -and (Split-Path -Parent $scratch) -eq $tempRoot -and
        (Split-Path -Leaf $scratch) -match '^stellar-lively-[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($output)
try {
    $names = @($zip.Entries | ForEach-Object { $_.FullName.Replace('\','/') })
    if ('LivelyInfo.json' -notin $names) {
        throw 'The zip must contain LivelyInfo.json at the archive root.'
    }
    if ($names | Where-Object { $_ -match '\.lively$' }) {
        throw 'The zip must not contain a .lively payload.'
    }
}
finally {
    $zip.Dispose()
}

& (Join-Path $PSScriptRoot 'Test-StellarWallpaperPackage.ps1') -Path $output -Kind Lively
Write-Output $output
