; Nexus OS installer (Inno Setup 6).
; Build: ISCC.exe /DSourceDir=<clean portable build> /DAppVersion=0.1.2 installer\NexusOS.iss
;
; Playnite treats itself as "installed" (and moves user data to %AppData%\Playnite) when unins000.exe sits
; next to the exe. The uninstaller therefore lives in a sub-folder, so Nexus OS keeps all its data in its own
; folder and never mixes with a regular Playnite install.

#ifndef SourceDir
  #define SourceDir "..\..\release\NexusOS"
#endif
#ifndef AppVersion
  #define AppVersion "0.1.2"
#endif

[Setup]
AppId={{6E2B7C1A-4F0D-4C55-9B4E-3A5D7E9F0C12}
AppName=Nexus OS
AppVersion={#AppVersion}
AppVerName=Nexus OS {#AppVersion}
AppPublisher=Shifter Artist
AppPublisherURL=https://github.com/shifterartist/NexusOS
AppSupportURL=https://github.com/shifterartist/NexusOS/issues
DefaultDirName={localappdata}\Programs\Nexus OS
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
UninstallFilesDir={app}\uninstall
UninstallDisplayIcon={app}\NexusOS-2.ico
UninstallDisplayName=Nexus OS
SetupIconFile={#SourceDir}\NexusOS-2.ico
OutputBaseFilename=NexusOS-{#AppVersion}-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=force
RestartApplications=no
LicenseFile=..\LICENSE.md

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "{cm:NxAutoStart,Nexus OS}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; settings and the library are created on first start; never overwrite them on update
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "config.json,library\*,ExtensionsData\*,*.log"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\config.json"; DestDir: "{app}"; Flags: onlyifdoesntexist

[Icons]
Name: "{autoprograms}\Nexus OS"; Filename: "{app}\Playnite.FullscreenApp.exe"; WorkingDir: "{app}"; IconFilename: "{app}\NexusOS-2.ico"
Name: "{autodesktop}\Nexus OS"; Filename: "{app}\Playnite.FullscreenApp.exe"; WorkingDir: "{app}"; IconFilename: "{app}\NexusOS-2.ico"; Tasks: desktopicon
Name: "{userstartup}\Nexus OS"; Filename: "{app}\Playnite.FullscreenApp.exe"; WorkingDir: "{app}"; IconFilename: "{app}\NexusOS-2.ico"; Tasks: autostart

[Run]
Filename: "{app}\Playnite.FullscreenApp.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,Nexus OS}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "taskkill.exe"; Parameters: "/F /IM Playnite.FullscreenApp.exe"; Flags: runhidden; RunOnceId: "KillFs"
Filename: "taskkill.exe"; Parameters: "/F /IM Playnite.DesktopApp.exe"; Flags: runhidden; RunOnceId: "KillDesk"

[UninstallDelete]
; the whole app folder, including the game library and caches created at run time
Type: filesandordirs; Name: "{app}"

[CustomMessages]
en.NxAutoStart=Start %1 when Windows starts (console mode)
ru.NxAutoStart=Запускать %1 вместе с Windows (режим консоли)
