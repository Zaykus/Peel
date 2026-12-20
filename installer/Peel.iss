; Peel Windows Installer Script (Inno Setup 6)
; Compiles standalone zero-prerequisite Peel Setup .exe with Start Menu, Desktop shortcut,
; Windows Explorer right-click integration (auto-installed & cleanly removed on uninstall),
; and per-user default installation (zero UAC required; optional All-Users install).

#ifndef AppVersion
  #define AppVersion "2.2.0"
#endif

#ifndef AppFileVersion
  #define AppFileVersion "2.2.0.0"
#endif

#ifndef SourceExe
  #define SourceExe "..\dist-standalone\Peel.exe"
#endif

#ifndef OutputDirPath
  #define OutputDirPath "..\dist-installer"
#endif

[Setup]
AppId={{8E7B42A1-6E1D-4D88-9F53-3B61D2F8E910}}
AppName=Peel
AppVersion={#AppVersion}
AppVerName=Peel {#AppVersion}
AppPublisher=Peel
AppPublisherURL=https://github.com/Zaykus/Peel
AppSupportURL=https://github.com/Zaykus/Peel/issues
AppUpdatesURL=https://github.com/Zaykus/Peel/releases
DefaultDirName={autopf}\Peel
DefaultGroupName=Peel
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir={#OutputDirPath}
OutputBaseFilename=Peel-Setup-v{#AppVersion}-win-x64
SetupIconFile=..\Assets\app.ico
UninstallDisplayIcon={app}\Peel.exe
UninstallDisplayName=Peel
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
WizardStyle=modern
DisableProgramGroupPage=yes
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
ChangesAssociations=yes
VersionInfoVersion={#AppFileVersion}
VersionInfoProductName=Peel
VersionInfoDescription=Peel Archive Unpacker Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "contextmenu"; Description: "Add 'Peel' to Windows Explorer right-click menu (.rar, .zip, .7z, .tar, ...)"; GroupDescription: "Windows Integration:"
Name: "apppaths"; Description: "Register Peel in Windows App Paths"; GroupDescription: "Windows Integration:"

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}\Licenses"; Flags: ignoreversion
Source: "..\Assets\UNRAR_LICENSE.txt"; DestDir: "{app}\Licenses"; Flags: ignoreversion
Source: "..\Assets\Fonts\OFL_LICENSE.txt"; DestDir: "{app}\Licenses"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Peel"; Filename: "{app}\Peel.exe"; Comment: "Extract massive multi-part archives on tight SSDs"
Name: "{autodesktop}\Peel"; Filename: "{app}\Peel.exe"; Tasks: desktopicon; Comment: "Extract massive multi-part archives on tight SSDs"

[Registry]
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\Peel.exe"; ValueType: string; ValueName: ""; ValueData: "{app}\Peel.exe"; Flags: uninsdeletekey; Tasks: apppaths
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\Peel.exe"; ValueType: string; ValueName: "Path"; ValueData: "{app}"; Flags: uninsdeletekey; Tasks: apppaths

[Run]
Filename: "{app}\Peel.exe"; Parameters: "--install-context-menu"; StatusMsg: "Registering Windows Explorer right-click menu..."; Flags: runhidden waituntilterminated; Tasks: contextmenu
Filename: "{app}\Peel.exe"; Description: "Launch Peel"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\Peel.exe"; Parameters: "--uninstall-context-menu"; RunOnceId: "PeelRemoveCtxMenu"; Flags: runhidden waituntilterminated

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\Peel\bin"
