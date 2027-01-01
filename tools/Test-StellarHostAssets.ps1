param([Parameter(Mandatory)][string]$HostDirectory)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'StellarWallpaperAssets.ps1')
$dll = Join-Path $HostDirectory 'AIMonitoring.Service.dll'
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll))
if ($assembly.GetName().Version.ToString(3) -ne $stellarVersion) { throw 'Host version mismatch.' }
foreach ($name in $stellarHostAssets) {
    $stream = $assembly.GetManifestResourceStream("Stellar.$name")
    if (!$stream) { throw "Missing embedded asset: $name" }
    try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
    finally { $stream.Dispose() }
    if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $stellarSource $name)).Hash) {
        throw "Host resource mismatch: $name"
    }
}
