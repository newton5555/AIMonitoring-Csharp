param(
    [Parameter(Mandatory)][string]$Path,
    [Parameter(Mandatory)][ValidateSet('Workshop','Lively')][string]$Kind,
    [string]$Prefix = ''
)
$ErrorActionPreference = 'Stop'
$fullPath = (Resolve-Path -LiteralPath $Path).Path
$required = @('index.html', 'wallpaper-config.js', 'telemetry-adapter.js', 'renderer.js',
    'connection.js', 'stellar-events.js', 'stellar-demo-data.js', 'stellar-data-panel.js',
    'lively-adapter.js', 'qoder-mark-transparent.png', 'preview.gif', 'LICENSE')
$required += if ($Kind -eq 'Workshop') { 'project.json' }
    else { 'LivelyInfo.json'; 'LivelyProperties.json'; 'style.css'; 'thumbnail.jpg' }
$allowed = @($required)
if ($Kind -eq 'Lively') {
    $allowed += ([char]0x4F7F).ToString() + [char]0x7528 + [char]0x8BF4 + [char]0x660E + '.txt'
}
$zip = $null
try {
    if (Test-Path -LiteralPath $fullPath -PathType Container) {
        if ($Prefix) { throw 'A staged wallpaper directory is always validated at its root.' }
        $names = @(Get-ChildItem -LiteralPath $fullPath -Force -Recurse -File |
            ForEach-Object { [IO.Path]::GetRelativePath($fullPath, $_.FullName).Replace('\','/') })
        $html = [IO.File]::ReadAllText((Join-Path $fullPath 'index.html'))
    } else {
        $zip = [IO.Compression.ZipFile]::OpenRead($fullPath)
        $entries = @($zip.Entries | Where-Object { $_.Name -and $_.FullName.Replace('\','/').StartsWith($Prefix, [StringComparison]::Ordinal) })
        $names = @($entries | ForEach-Object { $_.FullName.Replace('\','/').Substring($Prefix.Length) })
        $index = [array]::IndexOf($names, 'index.html')
        if ($index -lt 0) { throw "Archive is missing ${Prefix}index.html" }
        $reader = [IO.StreamReader]::new($entries[$index].Open())
        try { $html = $reader.ReadToEnd() } finally { $reader.Dispose() }
    }
    $missing = @($required | Where-Object { $_ -cnotin $names })
    $extras = @($names | Where-Object { $_ -cnotin $allowed })
    if ($missing.Count -or $extras.Count -or (@($names | Sort-Object -CaseSensitive -Unique)).Count -ne $names.Count) {
        throw "Invalid wallpaper files. Missing: $($missing -join ', '); unexpected: $($extras -join ', '); duplicates are not allowed."
    }

    # Check static URLs from the packed entry, not just the source HTML allowlist.
    $references = [regex]::Matches($html, '(?is)<(?:script|link|img)\b[^>]*\b(?:src|href)=["'']([^"'']+)["'']')
    $seenScripts = @()
    foreach ($match in $references) {
        $reference = $match.Groups[1].Value
        if ($reference.StartsWith('data:', [StringComparison]::OrdinalIgnoreCase)) { continue }
        if ($reference -cnotin $names) {
            throw "Packaged index.html refers to missing or external resource: $reference"
        }
        if ($match.Value -match '^<script\b') { $seenScripts += $reference }
    }
    foreach ($script in @($required | Where-Object { $_.EndsWith('.js') })) {
        if ($script -cnotin $seenScripts) { throw "Packaged index.html does not load $script" }
    }
    if ($Kind -eq 'Workshop' -and $html -notmatch '(?is)<style\b') { throw 'Workshop stylesheet must be inline.' }
} finally {
    if ($zip) { $zip.Dispose() }
}
