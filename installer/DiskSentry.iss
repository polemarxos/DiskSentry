; Inno Setup for DiskSentry.
; At the start it asks: install only for me (no administrator, in %LOCALAPPDATA%\Programs, the default)
; or for all users (administrator, in Program Files). Command line: /CURRENTUSER or /ALLUSERS.
; The app updates itself by replacing its files in this folder (it downloads the portable release file
; by its exact name, never the Setup), so in an all-users install the folder is made writable for users.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\app"
#endif

[Setup]
AppId={{F7BFE0F0-977A-573E-9E73-52682FC36C4F}
AppName=DiskSentry
AppVersion={#AppVersion}
AppVerName=DiskSentry {#AppVersion}
AppPublisher=polemarxos
AppPublisherURL=https://polemarxos.github.io/app/disksentry/
AppSupportURL=https://github.com/polemarxos/DiskSentry/issues
DefaultDirName={autopf}\DiskSentry
DefaultGroupName=DiskSentry
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
OutputDir=..\dist
OutputBaseFilename=DiskSentry-Setup-{#AppVersion}
SetupIconFile=..\DiskSentry\app.ico
UninstallDisplayIcon={app}\DiskSentry.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no

[Languages]
#if FileExists(CompilerPath + "Languages\Unofficial\Greek.isl")
Name: "greek"; MessagesFile: "compiler:Languages\Unofficial\Greek.isl"
#elif FileExists(CompilerPath + "Languages\Greek.isl")
Name: "greek"; MessagesFile: "compiler:Languages\Greek.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
; Self-update writes here, also in an all-users install.
Name: "{app}"; Permissions: users-modify

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[UninstallDelete]
; Files the app made itself (update leftovers, downloaded tools, settings, logs)
Type: files; Name: "{app}\DiskSentry*.old*"
Type: files; Name: "{app}\*.old.exe"
Type: filesandordirs; Name: "{app}\tools"

[Icons]
Name: "{group}\DiskSentry"; Filename: "{app}\DiskSentry.exe"
Name: "{group}\{cm:UninstallProgram,DiskSentry}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\DiskSentry"; Filename: "{app}\DiskSentry.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\DiskSentry.exe"; Description: "{cm:LaunchProgram,DiskSentry}"; Flags: nowait postinstall skipifsilent shellexec
