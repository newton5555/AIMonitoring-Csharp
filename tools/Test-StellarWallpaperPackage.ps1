param(
    [Parameter(Mandatory)][string]$Path,
    [Parameter(Mandatory)][ValidateSet('Workshop','Lively')][string]$Kind,
    [string]$Prefix = ''
)
$ErrorActionPreference = 'Stop'
$fullPath = (Resolve-Path -LiteralPath $Path).Path
. (Join-Path $PSScriptRoot 'StellarWallpaperAssets.ps1')
$required = $stellarFiles[$Kind]
$allowed = $required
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

    foreach ($name in $required) {
        $expected = [Security.Cryptography.SHA256]::HashData((Get-StellarAssetBytes $Kind $name))
        $stream = if ($zip) { $entries[[array]::IndexOf($names, $name)].Open() }
                  else { [IO.File]::OpenRead((Join-Path $fullPath $name)) }
        try { $actual = [Security.Cryptography.SHA256]::HashData($stream) } finally { $stream.Dispose() }
        if ([Convert]::ToHexString($expected) -ne [Convert]::ToHexString($actual)) {
            throw "$Kind resource mismatch: $name"
        }
    }
    if ($html -match 'diagnostics\.js') { throw 'Temporary diagnostics in wallpaper entry.' }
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
