# STELLAR 0.0.2

STELLAR is an animated Wallpaper Engine project for keeping local AI tool activity and quota status visible on your desktop. Subscribe to the [STELLAR Workshop project](https://steamcommunity.com/sharedfiles/filedetails/?id=3849464598); this GitHub release provides the optional Windows Host for live local data.

![STELLAR animated wallpaper preview](../wallpaper/stellar/preview.gif)

## What's new

- Qoder monitoring supports both Global and China installations, with separate Credits and Token views.
- Antigravity quota history retains the last valid observation with its original timestamp. Historical values are shown as historical and do not drive live quota state after their reset window expires.
- The wallpaper continues to animate with clearly labeled demo data when the Host is not running.
- The Windows package includes the tray app and local Host. The Wallpaper Engine project is also included in its own Workshop ZIP.

## Get started

1. Subscribe to the [STELLAR Workshop project](https://steamcommunity.com/sharedfiles/filedetails/?id=3849464598), or import `index.html` from the Workshop ZIP in Wallpaper Engine.
2. For live data, download `STELLAR-0.0.2-Windows-x64.zip` below and extract the complete folder.
3. Install the .NET 10 Desktop Runtime x64 and ASP.NET Core Runtime 10 x64, then run `Start-STELLAR.cmd`.
4. Use the wallpaper's connection status and the STELLAR tray menu to complete local pairing. The Host is limited to `127.0.0.1`; no provider credentials are packaged with the wallpaper.

### Workshop visibility

Steam may temporarily hide a new or updated Web wallpaper and mark it incompatible while its anti-spam review runs. This temporary status alone does not indicate a broken project. Wait for the check to clear; do not delete and re-upload. See the [Wallpaper Engine troubleshooting guidance](https://help.wallpaperengine.io/en/interface/exclude.html).

If the Host is not running, the wallpaper remains available in demo mode. Live quota availability depends on the local provider installation and its supported data source. Missing or expired quota is unknown; AGY historical values retain their observation time and are not current quota.

## Privacy and trademarks

Monitoring data and pairing remain on the local computer. STELLAR does not upload provider credentials to a STELLAR service. Official product names and marks identify integrations and remain the property of their respective owners. STELLAR is an independent community project and is not endorsed by those providers.

The release includes Windows x64 and Workshop ZIPs. Verify their SHA-256 values using `SHA256SUMS.txt`.
