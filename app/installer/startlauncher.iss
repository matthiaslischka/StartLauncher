; STARTLAUNCHER installer (Inno Setup 6.3 or later)
;
; Source of truth: STARTLAUNCHER-SPEC.md, sections 5 (files and folders), 7.1 (headless
; regenerate) and 11 (installation, upgrade, uninstall).
;
; Build (from the repository root, after `dotnet publish ... -o artifacts/publish`):
;   ISCC.exe /DAppVersion=1.2.3 /DSourceDir="%CD%\artifacts\publish" installer\startlauncher.iss
;
; Command line defines (all optional):
;   AppVersion         Version shown to the user and in Add/Remove Programs (default 1.0.0).
;                      May carry a pre-release suffix, e.g. 1.2.3-beta.1.
;   AppVersionNumeric  Four-part numeric file version for the setup exe's version resource
;                      (default 1.0.0.0). CI derives it from AppVersion.
;   SourceDir          Folder containing the published STARTLAUNCHER.exe (default
;                      ..\artifacts\publish, relative to this script).
;   OutputDir          Where the setup exe is written (default ..\artifacts\installer).
;
; Requires Inno Setup 6.3+ because of the "x64compatible" architecture identifier.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef AppVersionNumeric
  #define AppVersionNumeric "1.0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\installer"
#endif

#define AppName       "STARTLAUNCHER"
#define AppExeName    "STARTLAUNCHER.exe"
; AppPublisher must match "Publisher" in packaging/winget/*.installer.yaml (AppsAndFeaturesEntries).
#define AppPublisher  "Matthias Lischka"
#define AppURL        "https://github.com/matthiaslischka/startlauncher"
; Shown on the "How will you use it?" page when the user picks commercial use (§12).
#define LicenseURL    "https://matthiaslischka.github.io/startlauncher/license.html"

; Single-instance mutex. The App MUST create a named mutex with exactly this name
; (spec §10: "Single instance: a named mutex"). Inno uses it to detect a running
; STARTLAUNCHER during install/upgrade and uninstall, and asks the user to close it.
#define AppMutexName  "Local\STARTLAUNCHER-SingleInstance"

[Setup]
; Fixed AppId: never change it, otherwise upgrades become side-by-side installs.
; The leading "{{" escapes the brace.
AppId={{D057D028-2B29-414E-A3EE-1DFA6FCE2FD3}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
AppUpdatesURL={#AppURL}/releases
VersionInfoVersion={#AppVersionNumeric}
VersionInfoProductVersion={#AppVersionNumeric}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup

; §11: per-user install, no admin needed. PrivilegesRequiredOverridesAllowed is left at its
; default (blank), so neither /ALLUSERS nor an elevation dialog can switch to an admin install.
PrivilegesRequired=lowest

; §5.3 / §11: install folder holds binaries only.
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=yes
UsePreviousAppDir=yes

; §11: the app's own Start Menu entry is a single .lnk directly in Programs (created in
; [Icons]); no Start Menu group folder, because Programs\STARTLAUNCHER\ is an OWNED folder (§5.2).
DisableProgramGroupPage=yes

; §4 / §11: x64 only.
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0

; Running-app detection (see AppMutexName above). Restart Manager is a fallback.
AppMutex={#AppMutexName}
SetupMutex={#AppName}-Setup
CloseApplications=yes
RestartApplications=no

SetupIconFile=..\src\StartLauncher.App\Assets\startlauncher.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
OutputDir={#OutputDir}
OutputBaseFilename={#AppName}-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
; Self-contained single-file publish output (§4, D26). Debug symbols are not shipped.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Dirs]
; §5.1 / §11: create the local data folder if missing. Nothing is ever copied into it, so
; settings.json, the library and backups\ are never overwritten. uninsneveruninstall: the
; uninstaller must not remove it on its own; the [Code] section below decides what goes.
Name: "{localappdata}\{#AppName}"; Flags: uninsneveruninstall

[Icons]
; §5.2 / §11: exactly {userprograms}\STARTLAUNCHER.lnk, NEXT TO the owned folder
; {userprograms}\STARTLAUNCHER\, never inside it (regeneration would delete it).
; Removed automatically on uninstall.
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Comment: "Manage your STARTLAUNCHER shortcuts"

[Run]
; §7.1 item 5 / §11: after install AND upgrade, regenerate headlessly so the generated
; artifacts match the new generator version. Exit code 0 = ok, 1 = errors or library
; unreachable (§8.4: then it does nothing). Setup ignores the exit code on purpose.
Filename: "{app}\{#AppExeName}"; Parameters: "--regenerate"; StatusMsg: "Updating your Start Menu shortcuts..."; Flags: runhidden waituntilterminated

; Optional "Launch STARTLAUNCHER" checkbox on the final page (not in silent installs).
Filename: "{app}\{#AppExeName}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; §11: remove the install folder completely (binaries only, §5.3).
Type: filesandordirs; Name: "{app}"

[Code]
// ---------------------------------------------------------------------------------------------
// "How will you use STARTLAUNCHER?" (§12, honor system). The user must pick personal or commercial
// use before installing; commercial shows where to get a license, but setup continues either way.
// The answer is remembered (Inno "previous data" in the uninstall key), so upgrades skip the page.
// Silent installs (winget, /VERYSILENT) never show wizard pages and keep the previous answer.
// Inno still calls NextButtonClick in silent mode and aborts setup if it returns False, so the
// "please choose" check must never run there (a fresh silent install has no answer).
// ---------------------------------------------------------------------------------------------
var
  UsagePage: TWizardPage;
  PrivateRadio, CommercialRadio: TNewRadioButton;
  CommercialNote, LicenseLink: TNewStaticText;

procedure UsageChanged(Sender: TObject);
begin
  CommercialNote.Visible := CommercialRadio.Checked;
  LicenseLink.Visible := CommercialRadio.Checked;
end;

procedure LicenseLinkClick(Sender: TObject);
var
  ErrorCode: Integer;
begin
  ShellExecAsOriginalUser('open', '{#LicenseURL}', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
end;

procedure InitializeWizard();
var
  Previous: String;
begin
  UsagePage := CreateCustomPage(wpWelcome, 'How will you use {#AppName}?',
    'Personal use is free. Use in connection with paid work needs a commercial license.');

  PrivateRadio := TNewRadioButton.Create(UsagePage);
  PrivateRadio.Parent := UsagePage.Surface;
  PrivateRadio.Caption := '&Personal, non-commercial use';
  PrivateRadio.Top := 0;
  PrivateRadio.Width := UsagePage.SurfaceWidth;
  PrivateRadio.Height := ScaleY(22);
  PrivateRadio.OnClick := @UsageChanged;

  CommercialRadio := TNewRadioButton.Create(UsagePage);
  CommercialRadio.Parent := UsagePage.Surface;
  CommercialRadio.Caption := '&Commercial use (in connection with paid work)';
  CommercialRadio.Top := PrivateRadio.Top + PrivateRadio.Height + ScaleY(6);
  CommercialRadio.Width := UsagePage.SurfaceWidth;
  CommercialRadio.Height := ScaleY(22);
  CommercialRadio.OnClick := @UsageChanged;

  CommercialNote := TNewStaticText.Create(UsagePage);
  CommercialNote.Parent := UsagePage.Surface;
  CommercialNote.AutoSize := False;
  CommercialNote.WordWrap := True;
  CommercialNote.Top := CommercialRadio.Top + CommercialRadio.Height + ScaleY(16);
  CommercialNote.Width := UsagePage.SurfaceWidth;
  CommercialNote.Height := ScaleY(44);
  CommercialNote.Caption := 'Please buy a commercial license: a one-time payment, no subscription. ' +
    'Setup continues either way, and every feature works without a license.';

  LicenseLink := TNewStaticText.Create(UsagePage);
  LicenseLink.Parent := UsagePage.Surface;
  LicenseLink.Top := CommercialNote.Top + CommercialNote.Height + ScaleY(4);
  LicenseLink.Caption := 'Get a commercial license: {#LicenseURL}';
  LicenseLink.Font.Color := clBlue;
  LicenseLink.Font.Style := [fsUnderline];
  LicenseLink.Cursor := crHand;
  LicenseLink.OnClick := @LicenseLinkClick;

  // Nothing is preselected on a first install: the user has to choose.
  Previous := GetPreviousData('Usage', '');
  if Previous = 'commercial' then
    CommercialRadio.Checked := True
  else if Previous = 'private' then
    PrivateRadio.Checked := True;
  UsageChanged(nil);
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  // Upgrades: the user already answered on the first install.
  Result := (UsagePage <> nil) and (PageID = UsagePage.ID) and (GetPreviousData('Usage', '') <> '');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (not WizardSilent) and (UsagePage <> nil) and (CurPageID = UsagePage.ID)
     and not PrivateRadio.Checked and not CommercialRadio.Checked then
  begin
    MsgBox('Please choose how you will use {#AppName}.', mbInformation, MB_OK);
    Result := False;
  end;
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
var
  Usage: String;
begin
  if CommercialRadio.Checked then
    Usage := 'commercial'
  else if PrivateRadio.Checked then
    Usage := 'private'
  else
    Usage := GetPreviousData('Usage', ''); // silent install: keep what was answered before
  if Usage <> '' then
    SetPreviousData(PreviousDataKey, 'Usage', Usage);
end;

// §11 / D27 uninstall behaviour:
//  1. ALWAYS delete the three owned folders (§5.2), whatever they contain:
//       {userprograms}\STARTLAUNCHER\        (generated .lnk files)
//       {localappdata}\STARTLAUNCHER\scripts\
//       {localappdata}\STARTLAUNCHER\icons\
//     "No STARTLAUNCHER shortcut survives an uninstall."
//  2. Ask "Keep your shortcut library and settings?" (default: Keep; /SUPPRESSMSGBOXES
//     takes the default, i.e. Keep).
//  3. On Remove: delete settings.json, backups\, license.json and the library ONLY at its
//     default location {localappdata}\STARTLAUNCHER\startlauncher.json. settings.json is
//     deliberately NOT read: a library stored elsewhere (Dropbox, OneDrive, ...) may be in
//     use by other devices and is never touched. Then remove the data folder if empty.
// The running app is handled by AppMutex before this code runs.

const
  OwnedStartMenuFolderName = '{#AppName}';
  DataFolderName = '{#AppName}';

function DataDir(): String;
begin
  Result := ExpandConstant('{localappdata}\') + DataFolderName;
end;

procedure DeleteOwnedFolder(const Path: String);
begin
  if DirExists(Path) then
  begin
    // DelTree(Path, IsDir, DeleteFiles, DeleteSubdirsAlso): removes everything inside,
    // including files and subfolders STARTLAUNCHER did not create, then the folder itself.
    if not DelTree(Path, True, True, True) then
      Log('Could not completely delete owned folder: ' + Path);
  end;
end;

procedure DeleteDataFile(const Path: String);
begin
  if FileExists(Path) then
  begin
    if not DeleteFile(Path) then
      Log('Could not delete: ' + Path);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
  Answer: Integer;
begin
  // usUninstall fires right before the uninstaller starts removing installed files.
  if CurUninstallStep = usUninstall then
  begin
    Data := DataDir();

    // Step 1: owned folders, always (§5.2, §11).
    DeleteOwnedFolder(ExpandConstant('{userprograms}\') + OwnedStartMenuFolderName);
    DeleteOwnedFolder(Data + '\scripts');
    DeleteOwnedFolder(Data + '\icons');

    // Step 2: ask. IDYES = Keep (the default button and the suppressed default).
    Answer := SuppressibleMsgBox(
      'Keep your shortcut library and settings?' + #13#10#13#10 +
      'Yes (recommended): keep them. Reinstalling STARTLAUNCHER restores all your shortcuts.' + #13#10#13#10 +
      'No: delete settings, backups, the license file and the library in' + #13#10 +
      Data + #13#10#13#10 +
      'A library stored in another folder (for example Dropbox or OneDrive) is never deleted.',
      mbConfirmation, MB_YESNO, IDYES);

    // Step 3: remove local data only on an explicit "No".
    if Answer = IDNO then
    begin
      DeleteDataFile(Data + '\settings.json');
      DeleteDataFile(Data + '\license.json');
      // Default library location only (§5.1, §11). Never resolve libraryPath.
      DeleteDataFile(Data + '\startlauncher.json');
      if DirExists(Data + '\backups') then
      begin
        if not DelTree(Data + '\backups', True, True, True) then
          Log('Could not completely delete: ' + Data + '\backups');
      end;
      // Removes the folder only if it is now empty (unknown files are left alone).
      RemoveDir(Data);
    end;
  end;
end;
