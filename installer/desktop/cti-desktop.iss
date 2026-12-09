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
#endif

[Files]
Source: "{#PublishDirectory}\*"; DestDir: "{app}"; Excludes: "*.pdb,CtiCore.exe"; Flags: ignoreversion recursesubdirs
