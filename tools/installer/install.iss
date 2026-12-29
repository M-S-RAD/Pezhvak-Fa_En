; Pezhvak 2.0.1 - per-user Windows installer (Inno Setup 6/7)
; Build: iscc install.iss
; Output: ..\..\release\Pezhvak-Setup-x64.exe

#define AppName "Pezhvak"
#define AppVersion "2.0.1"
#define PublishDir "..\..\release\publish"
#define AppIcon "..\..\src\Pezhvak.App\Assets\pezhvak.ico"

[Setup]
AppId={{A1B2C3D4-1111-4A2B-9C3D-0E1F2A3B4C5D}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Pezhvak
AppPublisherURL=
AppSupportURL=
DefaultDirName={localappdata}\Programs\Pezhvak
DefaultGroupName=Pezhvak
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\..\release
OutputBaseFilename=Pezhvak-Setup-x64
SetupIconFile={#AppIcon}
UninstallDisplayIcon={app}\Pezhvak.exe
UninstallDisplayName=Pezhvak
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes
SetupLogging=yes
ChangesAssociations=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
; Mark login launches. Upgrade existing shortcuts without re-enabling an opt-out.
Name: "{userstartup}\Pezhvak"; Filename: "{app}\Pezhvak.exe"; Parameters: "--startup"; WorkingDir: "{app}"; Check: ShouldWriteStartup
Name: "{group}\Pezhvak"; Filename: "{app}\Pezhvak.exe"; Comment: "Keyboard language detector and sound cues"
Name: "{group}\Uninstall Pezhvak"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Pezhvak"; Filename: "{app}\Pezhvak.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Pezhvak.exe"; Parameters: "--show"; Description: "{cm:LaunchProgram,Pezhvak}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{userstartup}\Pezhvak.lnk"

[Code]
function ShouldWriteStartup: Boolean;
begin
  Result := FileExists(ExpandConstant('{userstartup}\Pezhvak.lnk')) or
            not FileExists(ExpandConstant('{localappdata}\Pezhvak\settings.json'));
end;