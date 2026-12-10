#define MyAppName "迈杰中控"
#define MyAppVersion "1.0.0"
#define MyAppExeName "MaijieController.exe"

[Setup]
AppId={{9E3A7C2B-5D4F-4B8A-9C61-2F7E8A1B3D54}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=SHXZ-OSS
AppPublisherURL=https://github.com/SHXZ-OSS/MaijieController
AppSupportURL=https://github.com/SHXZ-OSS/MaijieController/issues
AppUpdatesURL=https://github.com/SHXZ-OSS/MaijieController/releases
AppComments=https://github.com/SHXZ-OSS/MaijieController
DefaultDirName={autopf}\MaijieController
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=MaijieController-Setup-{#MyAppVersion}
SetupIconFile=..\app.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
VersionInfoVersion=1.0.0.0
VersionInfoProductName={#MyAppName}
VersionInfoCompany=SHXZ-OSS
CloseApplications=no
SetupLogging=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked

[Files]
Source: "..\publish\MaijieController\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""MaijieController"" /F"; Flags: runhidden; RunOnceId: "DeleteAutoStartTask"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  ExePath: String;
begin
  ExePath := ExpandConstant('{app}\{#MyAppExeName}');
  if FileExists(ExePath) then
  begin
    Exec(ExePath, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(3000);
  end;
  Result := '';
end;
