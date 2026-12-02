[Setup]
AppId=STELLAR-AIMonitoring-Host
AppName=STELLAR Host
AppVersion={#ReleaseVersion}
DefaultDirName={localappdata}\Programs\STELLAR Host
DefaultGroupName=STELLAR
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#ReleaseDir}
OutputBaseFilename=STELLAR-{#ReleaseVersion}-Windows-x64
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\Tray\AIMonitoring.Tray.exe
RestartApplications=no
AppMutex=Local\STELLAR.Host.Tray

[Tasks]
Name: "localdata"; Description: "Allow local applications to read wallpaper monitoring data without pairing"; GroupDescription: "Wallpaper connection:"; Flags: unchecked
Name: "login"; Description: "Start STELLAR Host when I sign in to Windows"; GroupDescription: "Startup:"; Flags: unchecked

[Files]
Source: "{#HostDir}\*"; DestDir: "{app}\Host"; Flags: recursesubdirs ignoreversion
Source: "{#TrayDir}\*"; DestDir: "{app}\Tray"; Flags: recursesubdirs ignoreversion
Source: "{#WallpaperDir}\*"; DestDir: "{app}\Wallpaper"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{group}\Start STELLAR Host"; Filename: "{app}\Tray\AIMonitoring.Tray.exe"
Name: "{group}\Wallpaper project folder"; Filename: "{app}\Wallpaper"
Name: "{userstartup}\STELLAR Host"; Filename: "{app}\Tray\AIMonitoring.Tray.exe"; Flags: runminimized; Tasks: login

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "STELLAR Host"; ValueData: """{app}\Tray\AIMonitoring.Tray.exe"""; Flags: uninsdeletevalue; Tasks: login
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "STELLAR Host"; Flags: deletevalue; Tasks: not login

[InstallDelete]
Type: files; Name: "{userstartup}\STELLAR Host.lnk"

[Run]
Filename: "{app}\Host\AIMonitoring.Service.exe"; Parameters: "--allow-local-wallpaper"; Flags: runhidden waituntilterminated; Tasks: localdata
Filename: "{app}\Host\AIMonitoring.Service.exe"; Parameters: "--require-wallpaper-pairing"; Flags: runhidden waituntilterminated; Tasks: not localdata
Filename: "{app}\Tray\AIMonitoring.Tray.exe"; Description: "Start STELLAR Host"; Flags: postinstall nowait skipifsilent
