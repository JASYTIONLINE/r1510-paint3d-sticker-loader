; Paint 3D Sticker Autoloader 0.1.1
; Compile with Inno Setup 6: ISCC setup.iss

#define AppName "Paint 3D Sticker Autoloader"
#define AppVersion "0.1.1"
#define AppPublisher "John Barkle"
#define AppExeName "Paint3DStickerLoader.Watcher.exe"
#define LibrariesDir "C:\Users\johnb\AppData\Local\StickerLibraries"

[Setup]
AppId={{B7E3A1C2-4F58-4D1A-9C0E-6A2B8F0D11E5}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/JASYTIONLINE/r1510-paint3d-sticker-loader
VersionInfoVersion=0.1.1.0
DefaultDirName={autopf}\Paint 3D Sticker Autoloader
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
OutputDir=installer
OutputBaseFilename=3D-Sticker-Autoloader-Setup
SetupIconFile=installer\app.ico
UninstallDisplayIcon={app}\app.ico
UninstallDisplayName={#AppName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Files]
Source: "src\Watcher\bin\Release\net8.0-windows\win-x64\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "installer\app.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{commonstartup}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\app.ico"
Name: "{commondesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\app.ico"

[Dirs]
Name: "{#LibrariesDir}\Default"; Flags: uninsneveruninstall

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch {#AppName}"; Flags: postinstall nowait skipifsilent runasoriginaluser

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExeName} /T', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(500);
  end;
end;
