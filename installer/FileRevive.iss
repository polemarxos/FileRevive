; Inno Setup for FileRevive. The app reads disks directly, so it always runs as administrator and is installed for all users.
; It updates itself with the zip of a release, never with this Setup.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\clean"
#endif

[Setup]
AppId={{7C1F0B52-9D3E-4B7A-8E46-2A5D90F3C61B}
AppName=FileRevive
AppVersion={#AppVersion}
AppVerName=FileRevive {#AppVersion}
AppPublisher=polemarxos
AppPublisherURL=https://polemarxos.github.io/
AppSupportURL=https://github.com/polemarxos/FileRevive/issues
DefaultDirName={autopf}\FileRevive
DefaultGroupName=FileRevive
DisableProgramGroupPage=yes
PrivilegesRequired=admin
OutputDir=..\dist
OutputBaseFilename=FileRevive-Setup-{#AppVersion}
SetupIconFile=..\FileRevive\app.ico
UninstallDisplayIcon={app}\FileRevive.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
; the app holds this while it runs; Setup asks to close it
AppMutex=FileRevive_SingleInstance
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

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[UninstallDelete]
; Files the app made itself (update leftovers, downloaded tools, settings, logs)
Type: files; Name: "{app}\FileRevive*.old*"
Type: files; Name: "{app}\*.old.exe"
Type: filesandordirs; Name: "{app}\tools"

[Icons]
Name: "{group}\FileRevive"; Filename: "{app}\FileRevive.exe"
Name: "{group}\{cm:UninstallProgram,FileRevive}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\FileRevive"; Filename: "{app}\FileRevive.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\FileRevive.exe"; Description: "{cm:LaunchProgram,FileRevive}"; Flags: nowait postinstall skipifsilent shellexec
