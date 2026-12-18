param(
    [Parameter(Mandatory = $true)]
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repoRoot 'wallpaper/stellar'
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)

# Require a fresh directory so stale files cannot enter the Workshop upload.
if (Test-Path -LiteralPath $output) {
    throw "Choose a fresh output directory: $output"
}

$runtimeFiles = @(
    'project.json'
    'preview.gif'
    'wallpaper-config.js'
    'telemetry-adapter.js'
    'stellar-events.js'
    'stellar-demo-data.js'
    'stellar-data-panel.js'
    'renderer.js'
    'qoder-mark-transparent.png'
    'connection.js'
    'lively-adapter.js'
)
$inputs = @($runtimeFiles | ForEach-Object { Join-Path $source $_ })
$inputs += Join-Path $repoRoot 'LICENSE'
foreach ($inputPath in $inputs) {
    if (!(Test-Path -LiteralPath $inputPath -PathType Leaf)) {
        throw "Missing Workshop input: $inputPath"
    }
}

# Keep the stylesheet inline for Wallpaper Engine's file-origin renderer.
$html = [IO.File]::ReadAllText((Join-Path $source 'index.html'))
$css = [IO.File]::ReadAllText((Join-Path $source 'style.css'))
$stylesheet = '<link rel="stylesheet" href="style.css">'
if (!$html.Contains($stylesheet) -or $css -match '</style') {
    throw 'Cannot inline the STELLAR stylesheet.'
}
$workshopHtml = $html.Replace($stylesheet, "<style>`n$css`n</style>")
$null = New-Item -Path $output -ItemType Directory
foreach ($inputPath in $inputs) {
    Copy-Item -LiteralPath $inputPath -Destination $output
}
$version = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
$manifest = Join-Path $output 'project.json'
$project = [IO.File]::ReadAllText($manifest) | ConvertFrom-Json
$project.description += " · STELLAR $version"
[IO.File]::WriteAllText($manifest, ($project | ConvertTo-Json -Depth 32))
[IO.File]::WriteAllText((Join-Path $output 'index.html'), $workshopHtml)

& (Join-Path $PSScriptRoot 'Test-StellarWallpaperPackage.ps1') -Path $output -Kind Workshop
Write-Output $output
