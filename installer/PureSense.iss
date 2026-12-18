[Setup]
AppId={{8F5E3B21-6A9C-4E1D-9B2A-7C4F1E8D5A30}
AppName=PureSense
AppVersion=1.0.0
VersionInfoVersion=1.0.0.0
AppPublisher=PureSense
DefaultDirName={localappdata}\Programs\PureSense
DefaultGroupName=PureSense
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=PureSense-Setup-1.0.0
SetupIconFile=..\src\Kopru.PureTray\PureSense.ico
UninstallDisplayIcon={app}\PureSense.exe
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
CloseApplicationsFilter=PureSense.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked
Name: "autostart"; Description: "Start PureSense automatically with Windows"; GroupDescription: "Startup:"

[Files]
Source: "..\publish\PureSense\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\PureSense"; Filename: "{app}\PureSense.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\PureSense"; Filename: "{app}\PureSense.exe"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{userstartup}\PureSense"; Filename: "{app}\PureSense.exe"; Parameters: "--startup"; WorkingDir: "{app}"; Tasks: autostart

[Run]
Filename: "{app}\PureSense.exe"; Description: "Launch PureSense"; Flags: nowait postinstall skipifsilent