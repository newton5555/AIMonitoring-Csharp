# Shared package allowlist and canonical entry transformations (PowerShell 7).
$stellarRoot = Split-Path -Parent $PSScriptRoot
$stellarSource = Join-Path $stellarRoot 'wallpaper/stellar'
$stellarVersion = ([xml](Get-Content (Join-Path $stellarRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
if ($stellarVersion -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid STELLAR version.' }
$stellarShared = @('wallpaper-config.js','telemetry-adapter.js','stellar-events.js','stellar-demo-data.js',
    'stellar-data-panel.js','renderer.js','connection.js','lively-adapter.js','qoder-mark-transparent.png')
$stellarHostAssets = $stellarShared + @('index.html','style.css','we-push.js')
$stellarFiles = @{
    Workshop = $stellarShared + @('index.html','preview.gif','LICENSE','project.json','we-push.js')
    Lively = $stellarShared + @('index.html','preview.gif','LICENSE','style.css','LivelyInfo.json',
        'LivelyProperties.json','thumbnail.jpg','使用说明.txt')
}
function Get-StellarAssetBytes([string]$Kind, [string]$Name) {
    $path = if ($Name -eq 'LICENSE') { Join-Path $stellarRoot $Name } else { Join-Path $stellarSource $Name }
    if ($Name -eq 'index.html') {
        $html = [IO.File]::ReadAllText($path)
        if (!$html.Contains('<body>')) { throw 'Missing version insertion point.' }
        $html = $html.Replace('<body>', "<body data-stellar-version=""$stellarVersion"">")
        if ($Kind -eq 'Workshop') {
            $html = $html.Replace('<script src="connection.js">','<script src="we-push.js"></script><script src="connection.js">')
            $css = [IO.File]::ReadAllText((Join-Path $stellarSource 'style.css'))
            $link = '<link rel="stylesheet" href="style.css">'
            if (!$html.Contains($link) -or $css -match '</style') { throw 'Cannot inline stylesheet.' }
            $html = $html.Replace($link, "<style>`n$css`n</style>")
        }
        return ,([Text.Encoding]::UTF8.GetBytes($html))
    }
    if ($Name -in 'project.json','LivelyInfo.json') {
        $info = [IO.File]::ReadAllText($path) | ConvertFrom-Json -AsHashtable
        if ($Kind -eq 'Workshop') {
            if ($info.type -ne 'web' -or $info.file -ne 'index.html') { throw 'Invalid Workshop entry.' }
            $info.description += " · STELLAR $stellarVersion"
        } else {
            if ($info.Type -ne 'web' -or $info.FileName -ne 'index.html') { throw 'Invalid Lively entry.' }
            $info.Desc += " · STELLAR $stellarVersion"
        }
        return ,([Text.Encoding]::UTF8.GetBytes(($info | ConvertTo-Json -Depth 64)))
    }
    return ,([IO.File]::ReadAllBytes($path))
}
function Write-StellarAssets([string]$Kind, [string]$Directory) {
    foreach ($name in $stellarFiles[$Kind]) {
        [IO.File]::WriteAllBytes((Join-Path $Directory $name), (Get-StellarAssetBytes $Kind $name))
    }
}
