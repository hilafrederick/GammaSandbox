; =====================================================================
; Inno Setup 6 Script for GammaSandbox (x64)
; Location: build/InnoSetup.iss
; =====================================================================

#define MyAppName "GammaSandbox"
#define MyAppPublisher "GammaSandbox Contributors"
#define MyAppExeName "GammaSandbox.exe"
#define MyAppIconSource "..\GammaSandbox\Assets\gammasandbox_logo.ico"
#define MyAppIconName "GammaSandbox-friendly.ico"

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\dist\staging"
#endif

#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

#ifndef OutputBaseFilename
  #define OutputBaseFilename MyAppName + "-v" + MyAppVersion + "-Setup"
#endif

; Fingerprint the packaged JSON files users may customize, using the actual staging files.
#define ProtectedJson(str RelativePath) "'" + RelativePath + "=" + GetSHA256OfFile(AddBackslash(SourceDir) + RelativePath) + "'"

[Setup]
; Unique application GUID for Windows installer recognition and clean upgrades
AppId={{8B3F2A41-7C6B-4819-A350-FD7B2D270FE1}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
InfoBeforeFile=InstallerLicenses.txt
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
Compression=lzma2/fast
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#MyAppIconName}
SetupIconFile={#MyAppIconSource}
; Refresh Explorer's icon cache after replacing the app and shortcut icons.
ChangesAssociations=yes
CloseApplications=yes
; Older uninstall logs contain recursive/wildcard deletions of engine, data and
; root JSON files. Replace those logs so upgrades also remove the unsafe rules.
; Files removed from future payloads may need explicit, narrowly scoped cleanup.
UninstallLogMode=overwrite

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Keep local portable preferences and session state out of the installer.
Source: "{#SourceDir}\*"; Excludes: "\LICENSE,\THIRD-PARTY-NOTICES.txt,\config"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#MyAppIconSource}"; DestDir: "{app}"; DestName: "{#MyAppIconName}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppIconName}"
Name: "{autoprograms}\{#MyAppName}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon; IconFilename: "{app}\{#MyAppIconName}"

[Run]
Filename: "{app}\engine\g4_worker_nai.exe"; Parameters: "--install-warmup"; WorkingDir: "{app}\engine"; StatusMsg: "Warming up Geant4 engine & physics cache..."; Flags: runhidden waituntilterminated skipifdoesntexist
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

; Inno Setup removes files it installed and empty directories automatically.
; Leave any user-created files and directories, including local config, intact.

[Code]
procedure LoadShippedDataHashes(Files: TStringList);
begin
  Files.Add({#ProtectedJson("data\presets\detectors.json")});
  Files.Add({#ProtectedJson("data\presets\environments.json")});
  Files.Add({#ProtectedJson("data\presets\containers.json")});
  Files.Add({#ProtectedJson("data\presets\encapsulations.json")});
  Files.Add({#ProtectedJson("data\presets\source_presets.json")});
  Files.Add({#ProtectedJson("data\radionuclides.json")});
  Files.Add({#ProtectedJson("data\examples\detector-nai.gsx.json")});
  Files.Add({#ProtectedJson("data\examples\source-cs137.gsx.json")});
  Files.Add({#ProtectedJson("data\examples\environment-shield.gsx.json")});
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
var
  Files: TStringList;
begin
  Files := TStringList.Create;
  try
    LoadShippedDataHashes(Files);
    Files.Add('InstallDir=' + ExpandConstant('{app}'));
    if not SetPreviousData(PreviousDataKey, 'ShippedDataHashes', Files.Text) then
      Log('Unable to record shipped data hashes; the next upgrade will back up existing data conservatively.');
  finally
    Files.Free;
  end;
end;

function CreateDataBackupDirectory(const Operation: String): String;
var
  BackupRoot, BaseDirectory: String;
  Suffix: Integer;
begin
  BackupRoot := ExpandConstant('{commonappdata}\GammaSandbox\catalog-backups');
  if not ForceDirectories(BackupRoot) then
    RaiseException('Could not create the backup folder: ' + BackupRoot);

  BaseDirectory := AddBackslash(BackupRoot) +
    GetDateTimeString('yyyy-mm-dd_hh-nn-ss', '-', '-') + '-' + Operation;
  Result := BaseDirectory;
  Suffix := 0;
  while DirExists(Result) or FileExists(Result) do
  begin
    Suffix := Suffix + 1;
    Result := BaseDirectory + '-' + IntToStr(Suffix);
  end;
  if not CreateDir(Result) then
    RaiseException('Could not create the backup folder: ' + Result);
end;

procedure BackupModifiedData(const Removing: Boolean);
var
  ShippedFiles, PreviousHashes: TStringList;
  InstallDir, RelativePath, SourceFile, DestinationFile: String;
  BackupDir, Operation, ActualHash, Notice: String;
  I: Integer;
begin
  InstallDir := ExpandConstant('{app}');
  BackupDir := '';
  ShippedFiles := TStringList.Create;
  PreviousHashes := TStringList.Create;
  try
    LoadShippedDataHashes(ShippedFiles);
    if Removing then
    begin
      Operation := 'uninstall';
      PreviousHashes.Text := ShippedFiles.Text;
    end
    else
    begin
      Operation := 'upgrade';
      PreviousHashes.Text := GetPreviousData('ShippedDataHashes', '');
      if PreviousHashes.IndexOf('InstallDir=' + InstallDir) < 0 then
        PreviousHashes.Clear;
    end;

    for I := 0 to ShippedFiles.Count - 1 do
    begin
      RelativePath := Copy(ShippedFiles[I], 1, Pos('=', ShippedFiles[I]) - 1);
      SourceFile := AddBackslash(InstallDir) + RelativePath;
      if not FileExists(SourceFile) then
        Continue;

      ActualHash := GetSHA256OfFile(SourceFile);
      // Legacy installs have no recorded hashes. Preserve all existing shipped
      // data files in that case because their customization status is unknown.
      if PreviousHashes.IndexOf(RelativePath + '=' + ActualHash) >= 0 then
        Continue;

      if BackupDir = '' then
        BackupDir := CreateDataBackupDirectory(Operation);
      DestinationFile := AddBackslash(BackupDir) + RelativePath;
      if not ForceDirectories(ExtractFileDir(DestinationFile)) then
        RaiseException('Could not create the backup folder for: ' + RelativePath);
      if not CopyFile(SourceFile, DestinationFile, True) then
        RaiseException('Could not back up: ' + SourceFile);
      if CompareText(GetSHA256OfFile(DestinationFile), ActualHash) <> 0 then
        RaiseException('Could not verify the backup of: ' + SourceFile);
      Log('Backed up ' + SourceFile + ' to ' + DestinationFile);
    end;

    if BackupDir <> '' then
    begin
      Notice := 'Existing GammaSandbox data files have been backed up to:' + #13#10#13#10 +
        BackupDir;
      Log(Notice);
      if Removing then
      begin
        if not UninstallSilent then
          MsgBox(Notice, mbInformation, MB_OK);
      end
      else if not WizardSilent then
        MsgBox(Notice, mbInformation, MB_OK);
    end;
  finally
    PreviousHashes.Free;
    ShippedFiles.Free;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  try
    BackupModifiedData(False);
  except
    Result := 'GammaSandbox could not back up existing data. Installation has been stopped to protect your files.' + #13#10#13#10 +
      GetExceptionMessage;
    Log(Result);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ErrorMessage: String;
begin
  if CurUninstallStep <> usUninstall then
    Exit;
  try
    BackupModifiedData(True);
  except
    ErrorMessage := 'GammaSandbox could not back up customized data. Uninstallation has been stopped to protect your files.' + #13#10#13#10 +
      GetExceptionMessage;
    Log(ErrorMessage);
    SuppressibleMsgBox(ErrorMessage, mbError, MB_OK, IDOK);
    Abort;
  end;
end;
