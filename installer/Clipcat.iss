#define MyAppName "Clipcat"
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0-local"
#endif
#define MyAppPublisher "Clipcat"
#define MyAppExeName "Clipcat.exe"

#ifndef SourceDir
  #define SourceDir "..\\artifacts\\publish\\win-x64"
#endif

#ifndef OutputDir
  #define OutputDir "..\\artifacts\\installer"
#endif

[Setup]
AppId={{4E7993F1-44B8-4D52-BBB6-FA313A806111}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\Clipcat
DefaultGroupName=Clipcat
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=Clipcat-win-x64-setup-{#MyAppVersion}
Compression=lzma
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
AppMutex=Local\Clipcat.Windows.SingleInstance

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Clipcat"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall Clipcat"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Clipcat"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch Clipcat"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if MsgBox(
      'Do you also want to remove Clipcat app data (settings and pairing) from your profile?',
      mbConfirmation,
      MB_YESNO
    ) = IDYES then
    begin
      DelTree(ExpandConstant('{userappdata}\Clipcat'), True, True, True);
    end;
  end;
end;
