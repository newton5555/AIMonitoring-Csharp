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
    'wallpaper-config.js'
    'telemetry-adapter.js'
    'renderer.js'
    'connection.js'
)
$inputs = @($runtimeFiles | ForEach-Object { Join-Path $source $_ })
$inputs += Join-Path $repoRoot 'LICENSE'
foreach ($inputPath in $inputs) {
    if (!(Test-Path -LiteralPath $inputPath -PathType Leaf)) {
        throw "Missing Workshop input: $inputPath"
    }
}

$html = [IO.File]::ReadAllText((Join-Path $source 'index.html'))
$css = [IO.File]::ReadAllText((Join-Path $source 'style.css'))
$stylesheetLink = '<link rel="stylesheet" href="style.css">'
if (!$html.Contains($stylesheetLink) -or $css -match '</style') {
    throw 'Cannot inline the STELLAR stylesheet into the Workshop entry.'
}

# Wallpaper Engine 2.8.42 preview crashed when loading the file:// stylesheet.
$workshopHtml = $html.Replace($stylesheetLink, "<style>`n$css`n</style>")
$null = New-Item -Path $output -ItemType Directory
foreach ($inputPath in $inputs) {
    Copy-Item -LiteralPath $inputPath -Destination $output
}
[IO.File]::WriteAllText((Join-Path $output 'index.html'), $workshopHtml)

Write-Output $output
