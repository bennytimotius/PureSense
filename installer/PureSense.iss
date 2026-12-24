[Setup]
AppId={{8F5E3B21-6A9C-4E1D-9B2A-7C4F1E8D5A30}
AppName=PureSense
AppVersion=1.3.5-pre1
VersionInfoVersion=1.3.5.0
AppPublisher=PureSense
DefaultDirName={localappdata}\Programs\PureSense
DefaultGroupName=PureSense
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=PureSense-Setup-1.3.5-pre1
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
Name: "installdotnet"; Description: "Download and install .NET 8 Desktop Runtime (required, not detected)"; GroupDescription: "Required components:"; Check: NeedDotNet8
Name: "installusbip"; Description: "Download and install usbip-win2 driver (required, not detected)"; GroupDescription: "Required components:"; Check: NeedUsbip
Name: "installhidhide"; Description: "Download and install HidHide driver (required, not detected)"; GroupDescription: "Required components:"; Check: NeedHidHide
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked
Name: "autostart"; Description: "Start PureSense automatically with Windows"; GroupDescription: "Startup:"

[Files]
Source: "..\publish\PureSense\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "install-drivers.ps1"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\PureSense"; Filename: "{app}\PureSense.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\PureSense"; Filename: "{app}\PureSense.exe"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{userstartup}\PureSense"; Filename: "{app}\PureSense.exe"; Parameters: "--startup"; WorkingDir: "{app}"; Tasks: autostart

[Run]
Filename: "{app}\PureSense.exe"; Description: "Launch PureSense"; Flags: nowait postinstall skipifsilent; Check: ShouldLaunchApp

[Code]
var
  DriversRebootRequired: Boolean;

function IsDotNet8DesktopInstalled(): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\8.*'), FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          Result := True;
          Break;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function IsUsbipInstalled(): Boolean;
begin
  Result :=
    FileExists(ExpandConstant('{commonpf64}\USBip\usbip.exe')) or
    FileExists(ExpandConstant('{commonpf32}\USBip\usbip.exe')) or
    RegKeyExists(HKEY_LOCAL_MACHINE, 'SYSTEM\CurrentControlSet\Services\usbip2_ude');
end;

function IsHidHideInstalled(): Boolean;
begin
  Result :=
    FileExists(ExpandConstant('{commonpf64}\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe')) or
    FileExists(ExpandConstant('{commonpf32}\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe')) or
    RegKeyExists(HKEY_LOCAL_MACHINE, 'SYSTEM\CurrentControlSet\Services\HidHide');
end;

function NeedDotNet8(): Boolean;
begin
  Result := not IsDotNet8DesktopInstalled();
end;

function NeedUsbip(): Boolean;
begin
  Result := not IsUsbipInstalled();
end;

function NeedHidHide(): Boolean;
begin
  Result := not IsHidHideInstalled();
end;

function NeedRestart(): Boolean;
begin
  Result := DriversRebootRequired;
end;

function ShouldLaunchApp(): Boolean;
begin
  Result := not DriversRebootRequired;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM PureSense.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1000);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  DoDotNet, DoUsbip, DoHidHide: Boolean;
  ScriptPath, FlagPath, Args: String;
  ResultCode, ShowCmd: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    DoDotNet := NeedDotNet8() and WizardIsTaskSelected('installdotnet');
    DoUsbip := NeedUsbip() and WizardIsTaskSelected('installusbip');
    DoHidHide := NeedHidHide() and WizardIsTaskSelected('installhidhide');
    if DoDotNet or DoUsbip or DoHidHide then
    begin
      ExtractTemporaryFile('install-drivers.ps1');
      ScriptPath := ExpandConstant('{tmp}\install-drivers.ps1');
      FlagPath := ExpandConstant('{tmp}\drivers-reboot.flag');
      Args := '-NoProfile -ExecutionPolicy Bypass -File "' + ScriptPath + '" -RebootFlagPath "' + FlagPath + '"';
      if DoDotNet then Args := Args + ' -InstallDotNet';
      if DoUsbip then Args := Args + ' -InstallUsbip';
      if DoHidHide then Args := Args + ' -InstallHidHide';
      WizardForm.StatusLabel.Caption := 'Installing required components...';
      ShowCmd := SW_SHOW;
      if WizardSilent() then ShowCmd := SW_HIDE;
      Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Args, '', ShowCmd, ewWaitUntilTerminated, ResultCode);
      if FileExists(FlagPath) then
        DriversRebootRequired := True;
    end;
  end;
end;
