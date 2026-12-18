param(
    [Parameter(Mandatory = $true)]
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repoRoot 'wallpaper/stellar'
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)

if ([IO.Path]::GetExtension($output) -ne '.zip') {
    throw "Lively packages must use a .zip extension: $output"
}

# Require a fresh path so a previous test zip cannot be reused by mistake.
if (Test-Path -LiteralPath $output) {
    throw "Choose a fresh output path: $output"
}

$runtimeFiles = @(
    'LivelyInfo.json'
    'LivelyProperties.json'
    'index.html'
    'style.css'
    'wallpaper-config.js'
    'telemetry-adapter.js'
    'stellar-events.js'
    'stellar-demo-data.js'
    'stellar-data-panel.js'
    'renderer.js'
    'connection.js'
    'lively-adapter.js'
    'preview.gif'
    'thumbnail.jpg'
    'qoder-mark-transparent.png'
)
$usageName = ([char]0x4F7F).ToString() + [char]0x7528 + [char]0x8BF4 + [char]0x660E + '.txt'

$inputs = @($runtimeFiles | ForEach-Object { Join-Path $source $_ })
$inputs += Join-Path $source $usageName
$inputs += Join-Path $repoRoot 'LICENSE'
foreach ($inputPath in $inputs) {
    if (!(Test-Path -LiteralPath $inputPath -PathType Leaf)) {
        throw "Missing Lively input: $inputPath"
    }
}

$html = [IO.File]::ReadAllText((Join-Path $source 'index.html'))
if ($html -notmatch 'lively-adapter\.js') {
    throw 'index.html must load lively-adapter.js so Customise still works after Host redirect.'
}
if ($html -match 'diagnostics\.js') {
    throw 'The Lively pack must not include the temporary mouse-occlusion diagnostics script.'
}

$info = [IO.File]::ReadAllText((Join-Path $source 'LivelyInfo.json'), [Text.Encoding]::UTF8) | ConvertFrom-Json
if ($info.Type -ne 'web' -or $info.FileName -ne 'index.html') {
    throw 'LivelyInfo.json must describe a web wallpaper with index.html as the entry.'
}

$parent = Split-Path -Parent $output
if ($parent) { $null = New-Item -ItemType Directory -Force -Path $parent }
$stage = Join-Path ([IO.Path]::GetTempPath()) ('stellar-lively-' + [guid]::NewGuid())
$null = New-Item -ItemType Directory -Path $stage
try {
    foreach ($inputPath in $inputs) {
        Copy-Item -LiteralPath $inputPath -Destination $stage
    }
    if (!(Test-Path -LiteralPath (Join-Path $stage 'LivelyInfo.json') -PathType Leaf)) {
        throw 'Staged package is missing LivelyInfo.json at the root.'
    }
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
