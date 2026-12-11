#ifndef AppVersion
  #error AppVersion must be provided by the packaging script
#endif
#ifndef PublishDirectory
  #error PublishDirectory must be provided by the packaging script
#endif

[Setup]
#ifdef SmokeBuild
AppId=Emecworks.CTI.Desktop.InstallSmoke
AppName=CTI Desktop Setup Test
DefaultDirName={tmp}\CTI-Desktop-Setup-Test
CreateUninstallRegKey=no
#else
AppId={{38F19CC7-BF31-473C-9D38-C203582B1186}
AppName=CTI Desktop
DefaultDirName={localappdata}\Programs\Emecworks\CTI
#endif
AppVersion={#AppVersion}
AppPublisher=Emecworks
AppPublisherURL=https://emecworks.com/
UninstallDisplayIcon={app}\CtiDesktop.exe
SetupIconFile={#SourcePath}..\..\app\cti-desktop\Assets\cti.ico
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableStartupPrompt=yes
CloseApplications=no
RestartApplications=no
OutputBaseFilename=CTI-Desktop-Setup-Windows-x64

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

#ifndef SmokeBuild
[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Icons]
Name: "{userprograms}\CTI Desktop"; Filename: "{app}\CtiDesktop.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\CTI Desktop"; Filename: "{app}\CtiDesktop.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\CtiDesktop.exe"; Description: "{cm:LaunchProgram,CTI Desktop}"; Flags: postinstall nowait skipifsilent unchecked

[UninstallRun]
Filename: "{app}\CtiDesktop.exe"; Parameters: "--startup-remove"; Flags: runhidden; RunOnceId: "RemoveCtiDesktopBackgroundTask"

[CustomMessages]
english.BackgroundTitle=Background RSS checks
english.BackgroundDescription=Check selected daily RSS sources even when CTI is closed.
english.BackgroundDetails=CTI will not open a window, start while on battery power or wake your computer. You can turn this off in Settings.
english.BackgroundOptIn=Start CTI in the background at sign-in
english.BackgroundFailed=Windows could not update the background task. CTI was installed; you can review this option in Settings.
turkish.BackgroundTitle=Arka plan haber kontrolü
turkish.BackgroundDescription=CTI kapalıyken de günlük kontrolü açık kaynaklara bak.
turkish.BackgroundDetails=CTI pencere açmaz, pilde başlamaz ve bilgisayarı uyandırmaz. Bu seçeneği Ayarlar'dan kapatabilirsin.
turkish.BackgroundOptIn=Oturum açınca arka planda başlat
turkish.BackgroundFailed=Windows arka plan görevini güncelleyemedi. CTI kuruldu; bu seçeneği Ayarlar'dan kontrol edebilirsin.
#endif

[Files]
Source: "{#PublishDirectory}\*"; DestDir: "{app}"; Excludes: "*.pdb,CtiCore.exe"; Flags: ignoreversion recursesubdirs

#ifndef SmokeBuild
[Code]
var
  BackgroundPage: TInputOptionWizardPage;

procedure InitializeWizard();
var
  SavedChoice: Cardinal;
begin
  BackgroundPage := CreateInputOptionPage(wpSelectTasks, CustomMessage('BackgroundTitle'),
    CustomMessage('BackgroundDescription'), CustomMessage('BackgroundDetails'), False, False);
  BackgroundPage.Add(CustomMessage('BackgroundOptIn'));
  if RegQueryDWordValue(HKCU, 'Software\Emecworks\CTI Desktop', 'BackgroundRefresh', SavedChoice) then
    BackgroundPage.Values[0] := SavedChoice = 1
  else
    BackgroundPage.Values[0] := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Command: String;
  ExitCode: Integer;
begin
  { Silent installs never add or change a background task implicitly. }
  if (CurStep <> ssPostInstall) or WizardSilent() then
    Exit;
  if BackgroundPage.Values[0] then
    Command := '--startup-enable'
  else
    Command := '--startup-disable';
  if (not Exec(ExpandConstant('{app}\CtiDesktop.exe'), Command, ExpandConstant('{app}'),
      SW_HIDE, ewWaitUntilTerminated, ExitCode)) or (ExitCode <> 0) then
    SuppressibleMsgBox(CustomMessage('BackgroundFailed'), mbInformation, MB_OK, IDOK);
end;
#endif
