; Build: ISCC /DArch=x64 /DAppVersion=26.12.30 /DSourceDir=<publish dir> /DOutDir=<out> EntityTaskbar.iss
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef AppVersion
  #define AppVersion "26.12.30"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish-" + Arch
#endif
#ifndef OutDir
  #define OutDir "..\artifacts\installer"
#endif

[Setup]
AppId={{B7C3E7A2-4D0E-4F57-9E41-6C0E9A7D1F31}
AppName=Entity Taskbar
AppVersion={#AppVersion}
AppPublisher=Entity Corporation
AppPublisherURL=https://github.com/TabishAliMughal/Entity-VerticalTaskbar_utility
DefaultDirName={autopf}\Entity Taskbar
DefaultGroupName=Entity Taskbar
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutDir}
OutputBaseFilename=EntityTaskbar-{#AppVersion}-{#Arch}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\EntityTaskbar.exe
SetupIconFile=..\src\App\app.ico
LicenseFile=..\LICENSE
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
CloseApplications=force
; Same AppId as "Entity Vertical Taskbar", so this upgrades it. The old copy must be exited first (it then puts Windows back).
AppMutex=Local\EntityCorporation.VerticalTaskbar
UsePreviousAppDir=no
UsePreviousGroup=no

[InstallDelete]
Type: filesandordirs; Name: "{autopf}\Entity Vertical Taskbar"
Type: filesandordirs; Name: "{autoprograms}\Entity Vertical Taskbar"

[Tasks]
Name: "autostart"; Description: "Start Entity Taskbar when I sign in"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Entity Taskbar"; Filename: "{app}\EntityTaskbar.exe"
Name: "{group}\Uninstall"; Filename: "{uninstallexe}"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "EntityTaskbar"; ValueData: """{app}\EntityTaskbar.exe"" --tray"; Flags: uninsdeletevalue; Tasks: autostart
; Start-with-Windows set under the old name (by the old installer or the app) moves to the new one.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "EntityTaskbar"; ValueData: """{app}\EntityTaskbar.exe"" --tray"; Flags: uninsdeletevalue; Check: HadOldAutostart
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "EntityVerticalTaskbar"; Flags: deletevalue

[Run]
Filename: "{app}\EntityTaskbar.exe"; Description: "Start Entity Taskbar"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\EntityTaskbar.exe"; Parameters: "--restore"; Flags: runhidden waituntilterminated; RunOnceId: "RestoreTaskbar"

[Code]
function HadOldAutostart: Boolean;
begin
  Result := RegValueExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'EntityVerticalTaskbar');
end;

// UninstallSilent only exists while uninstalling; an [UninstallDelete] Check runs during Setup and raised an error there.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
    if MsgBox('Keep your Entity Taskbar settings?', mbConfirmation, MB_YESNO) = IDNO then
    begin
      DelTree(ExpandConstant('{localappdata}\EntityTaskbar'), True, True, True);
      DelTree(ExpandConstant('{localappdata}\EntityVerticalTaskbar'), True, True, True);
    end;
end;
