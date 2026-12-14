; Built by build.ps1, which publishes the app into "publish" and passes the version.

#ifndef AppVersion
  #error AppVersion is not defined. Run build.ps1 instead of compiling this file directly.
#endif

#define AppName "AeroLite"
#define AppExe "AeroLite.exe"
#define StartupTaskName "AeroLite"
#define AppGuid "BDB2DACB-4975-4F0E-B069-4B37382F9A8D"

[Setup]
AppId={{{#AppGuid}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
; The startup task runs the app elevated at sign-in, so the folder must be one only administrators can change.
DefaultDirName={autopf}\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; Setup closes the app itself, through the app's own exit argument.
CloseApplications=no
WizardStyle=modern
SetupIconFile=..\src\AeroLite.App\Assets\aerolite.ico
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}
OutputDir=output
OutputBaseFilename=AeroLite-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes

[Tasks]
; Asked only the first time. After that the choice is on the app's Settings tab, and an update leaves it alone.
Name: "startup"; Description: "Start {#AppName} when I sign in to Windows"; Check: IsFirstInstall

[InstallDelete]
Type: filesandordirs; Name: "{app}\*"

[Files]
Source: "publish\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{commonprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Comment: "Fan, battery and keyboard control for the AERO 15"

[Run]
Filename: "{app}\{#AppExe}"; Parameters: "--enable-startup"; Tasks: startup; StatusMsg: "Setting up the start with Windows..."
; The app needs administrator rights, which the user who started Setup may not have without it.
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallRun]
Filename: "{app}\{#AppExe}"; Parameters: "--exit"; Flags: skipifdoesntexist; RunOnceId: "StopApp"
Filename: "{sys}\taskkill.exe"; Parameters: "/im {#AppExe} /f"; Flags: runhidden; RunOnceId: "KillApp"
Filename: "{sys}\schtasks.exe"; Parameters: "/delete /tn ""{#StartupTaskName}"" /f"; Flags: runhidden; RunOnceId: "RemoveStartupTask"

[UninstallDelete]
; Setup only removes folders it created, and the folder can be older than the first install.
Type: dirifempty; Name: "{app}"

[Code]
const
  SupportedManufacturer = 'GIGABYTE';
  SupportedModel = 'AERO 15 XD';
  SupportedSku = 'P75XD';
  FirmwareClassName = 'GB_WMIACPI_Get';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#AppGuid}}_is1';

var
  FirstInstall: Boolean;

function IsFirstInstall(): Boolean;
begin
  Result := FirstInstall;
end;

function ReadComputer(var Manufacturer, Model, Sku: String): Boolean;
var
  Locator, Services, Systems, Item: Variant;
begin
  Result := False;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Services := Locator.ConnectServer('.', 'root\CIMV2');
    Systems := Services.ExecQuery('SELECT Manufacturer, Model, SystemSKUNumber FROM Win32_ComputerSystem');
    Item := Systems.ItemIndex(0);
    Manufacturer := Item.Manufacturer;
    Model := Item.Model;
    Sku := Item.SystemSKUNumber;
    Manufacturer := Trim(Manufacturer);
    Model := Trim(Model);
    Sku := Trim(Sku);
    Result := True;
  except
  end;
end;

// The class comes from a file that Gigabyte's Control Center installs and that AeroLite may not ship.
function FirmwareInterfaceFound(): Boolean;
var
  Locator, Services, FirmwareClass: Variant;
begin
  Result := False;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Services := Locator.ConnectServer('.', 'root\WMI');
    FirmwareClass := Services.Get(FirmwareClassName);
    Result := True;
  except
  end;
end;

// The app refuses to run on any other model. Saying so here saves installing it first.
// If Windows does not answer the question, Setup goes on and the app makes the check.
function InitializeSetup(): Boolean;
var
  Manufacturer, Model, Sku: String;
begin
  Result := True;
  // Read once at the start, because Setup writes this key itself before it is done.
  FirstInstall := not RegKeyExists(HKLM, UninstallKey);
  if not ReadComputer(Manufacturer, Model, Sku) then
    exit;

  if (Manufacturer <> SupportedManufacturer) or (Model <> SupportedModel) or (Sku <> SupportedSku) then
  begin
    SuppressibleMsgBox(
      '{#AppName} only supports the ' + SupportedManufacturer + ' ' + SupportedModel + ' (' + SupportedSku + ').' + #13#10#13#10 +
      'This computer is ' + Manufacturer + ' ' + Model + ' (' + Sku + '), so nothing was installed.',
      mbError, MB_OK, IDOK);
    Result := False;
    exit;
  end;

  if not FirmwareInterfaceFound() then
    Result := SuppressibleMsgBox(
      'Windows does not offer the firmware interface that {#AppName} uses. Gigabyte Control Center installs it, ' +
      'so Control Center has to stay installed. It does not have to run.' + #13#10#13#10 +
      'Without it {#AppName} cannot read or change anything. Install anyway?',
      mbConfirmation, MB_YESNO, IDYES) = IDYES;
end;

// The exit argument lets the app finish what it is doing. The kill is for a copy that did not react.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Executable: String;
  ExitCode: Integer;
begin
  Result := '';
  Executable := ExpandConstant('{app}\{#AppExe}');
  if FileExists(Executable) then
    Exec(Executable, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ExitCode);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/im {#AppExe} /f', '', SW_HIDE, ewWaitUntilTerminated, ExitCode);
end;
