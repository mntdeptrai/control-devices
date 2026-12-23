#ifndef AppVersion
  #define AppVersion "1.0.1"
#endif

[Setup]
AppId={{7D5E4C9A-2F6B-4B18-A3C1-9F6E8D1C4A2B}
AppName=MirrorDevices
AppVersion={#AppVersion}
AppPublisher=MirrorDevices
DefaultDirName={autopf}\MirrorDevices
DefaultGroupName=MirrorDevices
DisableProgramGroupPage=yes
OutputDir=..\release-out
OutputBaseFilename=MirrorDevices-Setup-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"

[Files]
Source: "..\dist\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\MirrorDevices"; Filename: "{app}\MirrorDevices.exe"
Name: "{autodesktop}\MirrorDevices"; Filename: "{app}\MirrorDevices.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MirrorDevices.exe"; Description: "Launch MirrorDevices"; Flags: nowait postinstall skipifsilent
