; installer/JLNotes.iss -- JL Notes installer.
;
; JL Notes is a per-user WPF sticky-notes tray app that shares markdown notes
; with Claude Code. This is a PERSONAL PRODUCTIVITY TOOL, NOT medical software --
; there are deliberately no HIPAA / drive-encryption / data-handling gates here.
; Notes live in %USERPROFILE%\.jlnotes and are treated as the user's documents:
; never touched on install, preserved on uninstall unless the user opts out.
; A notes folder picked in Settings (a Dropbox folder shared by several PCs) is
; never touched by install or uninstall at all; only this PC's own folder is.
;
; The wizard chrome (modern style, branded top-right image, fresh / upgrade /
; repair / downgrade detection, disk precheck, kill-the-running-tray-app before
; overwrite, clean version stamping) is modeled on the CorVascular vg-fleet
; installer, but stripped to what a normal desktop app needs and rebranded to
; JL Notes. The .NET Desktop Runtime bootstrap is JL-Notes-specific.

#define MyAppName        "JL Notes"
; Version is normally injected by build.ps1 (/DMyAppVersion=X.Y.Z) from the
; single source of truth in src\JLNotes\JLNotes.csproj. This fallback only
; applies when ISCC is run by hand without that switch.
#ifndef MyAppVersion
  #define MyAppVersion   "1.1.0"
#endif
#define MyAppExeName     "JLNotes.exe"
#define MyAppPublisher   "JL"
; AppId -- DO NOT change between versions. It is the upgrade key, and matches the
; original setup.iss so this installs cleanly over an existing 1.0.0.
#define MyAppId          "{A1B2C3D4-E5F6-7890-ABCD-EF1234567890}"
#define MyAppComments    "Sticky-notes app that shares markdown notes with Claude Code."
#define MyAppDefaultDir  "{autopf}\JLNotes"

; .NET 10 Desktop Runtime bootstrap (framework-dependent build -> needs the runtime).
#define DotNetVersion      "10"
#define DotNetInstallerUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"

[Setup]
AppId={{#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppComments={#MyAppComments}
VersionInfoVersion={#MyAppVersion}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup
VersionInfoCopyright=MIT License
DefaultDirName={#MyAppDefaultDir}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
; Show the Welcome page -- we customize its text per install scenario in [Code].
DisableWelcomePage=no
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
OutputDir=Output
OutputBaseFilename=JLNotes-Setup-{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; The setup .exe icon + wizard title-bar/taskbar icon.
SetupIconFile=..\src\JLNotes\tray.ico
; The JL Notes mark in the top-right of every inner page. Inno picks the size
; closest to the running display scale; baked onto white (BMP has no alpha).
WizardSmallImageFile=branding\JLNWizardSmall-055.bmp,branding\JLNWizardSmall-069.bmp,branding\JLNWizardSmall-083.bmp,branding\JLNWizardSmall-097.bmp,branding\JLNWizardSmall-110.bmp,branding\JLNWizardSmall-124.bmp,branding\JLNWizardSmall-138.bmp
WizardSmallImageBackColor=$FFFFFF
; MIT license shown on its own page, and shipped next to the exe.
LicenseFile=..\LICENSE
; Auto-write a setup log to %TEMP%\Setup Log YYYY-MM-DD #NNN.txt on every run,
; so a failed install can be diagnosed after the fact.
SetupLogging=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Per-user install -- no admin rights needed. (The .NET runtime sub-installer
; will raise its own UAC prompt if the runtime is actually missing.)
PrivilegesRequired=lowest
; Force-close a running JL Notes (it's a tray app holding its files open) so an
; upgrade can overwrite them. PrepareToInstall in [Code] also taskkills it.
CloseApplications=force
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
; Friendlier wording than Inno's stock strings.
SelectDirDesc=Choose where {#MyAppName} should be installed, then click Next.
ReadyLabel1=Setup is ready to install {#MyAppName} on your computer.
ReadyLabel2a=Click Install to continue. Your existing notes are never touched.

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional shortcuts:"
; Auto-start is opt-in: unchecked by default on install. After install the
; in-app Settings window ("Launch JL Notes when Windows starts") owns the same
; HKCU Run value, so users can flip it either way without reinstalling.
Name: "startupicon"; Description: "&Launch JL Notes when Windows starts"; GroupDescription: "Startup:"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; License redistributed next to the exe so the installed version is self-describing.
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "License.txt"; Flags: ignoreversion
; The icon the shortcuts below name, from the same file the exe and Setup are
; branded with. The publish folder does not hold it (the app carries it inside), so
; it is shipped by name here. Taskbar pins made from a shortcut name this path too,
; so an update that lays it down also mends a pin from an install that lacked it.
Source: "..\src\JLNotes\tray.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}";                       Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\tray.ico"
Name: "{group}\Uninstall {#MyAppName}";             Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}";                 Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\tray.ico"; Tasks: desktopicon

[Registry]
; Per-user auto-start. uninsdeletevalue cleans it on uninstall. Same value name
; and format as SettingsService.SetAutoStart, which owns this key after install.
; --minimized keeps a boot launch in the tray instead of popping the panel.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; \
  ValueType: string; ValueName: "JLNotes"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; \
  Flags: uninsdeletevalue; Tasks: startupicon

[Run]
; Install the .NET 10 Desktop Runtime only if it's actually missing. The .exe is
; downloaded in PrepareToInstall (works in silent mode too) to {tmp} first.
Filename: "{tmp}\windowsdesktop-runtime-win-x64.exe"; Parameters: "/install /quiet /norestart"; \
  StatusMsg: "Installing .NET {#DotNetVersion} Desktop Runtime..."; \
  Check: not IsDotNetInstalled; Flags: skipifdoesntexist

; Setup never starts JL Notes as its own child. Launch.iss hands Explorer a
; shortcut to the app instead, and its header says why. Its two lines are the
; Launch box on the Finished page (ticked by default) and the relaunch after a
; silent upgrade. A silent upgrade never shows the Finished page, so Setup
; brings back the app it closed. That line is for the in-app self-updater: it
; passes /RELAUNCHVISIBLE=1 so the panel the user was looking at comes back up.
#define MySilentStart "WasAppRunningAtStart and RelaunchVisible"
#include "Launch.iss"

; Any other silent upgrade brings the app back tray-only (--minimized), like a
; boot launch. Explorer cannot pass an option to a program, so a second shortcut
; carries it.
[Icons]
Name: "{app}\{#MyAppName} (in the tray)"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--minimized"

#define StartInTray ViaExplorer('{app}\' + MyAppName + ' (in the tray).lnk')
[Run]
{#StartInTray}; Flags: nowait skipifnotsilent; Check: WasAppRunningAtStart and not RelaunchVisible

[UninstallDelete]
; Remove the install dir (shipped files are auto-removed; this sweeps any
; leftover empty folders). The user's notes under %USERPROFILE%\.jlnotes are
; NOT listed here -- they are handled by the opt-in prompt in [Code].
Type: filesandordirs; Name: "{app}"

[Code]
const
  NotesSubPath = '\.jlnotes';
  // Per-user (PrivilegesRequired=lowest) -> Inno registers uninstall info in HKCU.
  UninstallRegKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#MyAppId}_is1';
  MinDiskSpaceMb  = 250;

var
  // Install-state flags, set in InitializeSetup, consumed by CurPageChanged.
  IsFreshInstall: Boolean;
  IsUpgrade: Boolean;       // installed < this version
  IsRepair: Boolean;        // installed == this version
  IsDowngrade: Boolean;     // installed > this version (user confirmed)
  InstalledVersion: String; // empty if no prior install

  // Set in InitializeUninstall by the keep-my-notes prompt; read in
  // CurUninstallStepChanged to actually delete the notes folder.
  WipeNotes: Boolean;

  // Whether a tray instance was running when install began (PrepareToInstall);
  // lets a silent upgrade relaunch the app it killed.
  AppWasRunning: Boolean;

// [Run] Check function: relaunch only what we stopped.
function WasAppRunningAtStart(): Boolean;
begin
  Result := AppWasRunning;
end;

// [Run] Check function: the in-app self-updater (UpdateService) passes
// /RELAUNCHVISIBLE=1 so the relaunch opens the panel; anything else gets the
// tray-only relaunch.
function RelaunchVisible(): Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCHVISIBLE|0}') = '1';
end;

{ ---------- shell icon-cache refresh (taskbar / desktop / Start) ---------- }
// On an upgrade the .exe and tray.ico are replaced, but Windows keeps painting
// the OLD cached icon on pinned taskbar buttons and existing shortcuts until the
// shell is told to re-read them. (Inno already overwrites the Start Menu / desktop
// shortcuts and force-closes the running tray app before copying files; this is the
// remaining gap.) SHChangeNotify(SHCNE_ASSOCCHANGED) forces Explorer to refresh
// icons so the current JL Notes mark shows up everywhere -- no sign-out needed.
const
  SHCNE_ASSOCCHANGED = $08000000;
  SHCNF_IDLIST       = $0000;

procedure SHChangeNotify(wEventId: Integer; uFlags: Cardinal; dwItem1, dwItem2: Cardinal);
  external 'SHChangeNotify@shell32.dll stdcall';

procedure RefreshShellIcons();
begin
  SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, 0, 0);
end;

{ ---------- .NET runtime detection ---------- }

function IsDotNetInstalled: Boolean;
var
  ResultCode: Integer;
begin
  Result := False;
  if Exec('cmd.exe',
          '/c dotnet --list-runtimes 2>nul | findstr /C:"Microsoft.WindowsDesktop.App {#DotNetVersion}."',
          '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Result := (ResultCode = 0);
end;

{ ---------- running-app detection / kill ---------- }

function IsAppRunning(): Boolean;
var
  ResultCode: Integer;
  TmpFile: String;
  Lines: TArrayOfString;
  i: Integer;
begin
  Result := False;
  TmpFile := ExpandConstant('{tmp}\jln-tasklist.txt');
  if Exec(ExpandConstant('{cmd}'),
          '/c tasklist /NH /FO CSV /FI "IMAGENAME eq {#MyAppExeName}" > "' + TmpFile + '"',
          '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    if LoadStringsFromFile(TmpFile, Lines) then
      for i := 0 to GetArrayLength(Lines) - 1 do
        if Pos('{#MyAppExeName}', Lines[i]) > 0 then
        begin
          Result := True;
          Break;
        end;
    DeleteFile(TmpFile);
  end;
end;

// After the kill Windows can hold the exe a moment longer: its image is still mapped,
// or a service has it open. HQ's installer met the Program Compatibility Assistant
// doing that on 2026-11-30, and that silent upgrade failed. So StopApp waits until the
// exe is free, the way HQ's installer does, instead of for a fixed time. A file still
// held after the wait is left to Restart Manager (CloseApplications=force).
// IsFileFree: CreateFileW with no sharing fails with ERROR_SHARING_VIOLATION while any
// handle or mapped image remains. Integer for the handle: Windows handles carry 32
// significant bits in a 32- or 64-bit Setup.
const
  GENERIC_READ = $80000000;
  OPEN_EXISTING = 3;
  ERROR_SHARING_VIOLATION = 32;
  INVALID_HANDLE = -1;
  FILE_FREE_WAIT_MS = 15000;
  FILE_FREE_POLL_MS = 250;

function CreateFileW(lpFileName: String; dwDesiredAccess, dwShareMode, lpSecurityAttributes,
  dwCreationDisposition, dwFlagsAndAttributes, hTemplateFile: Cardinal): Integer;
  external 'CreateFileW@kernel32.dll stdcall';
function CloseHandle(hObject: Integer): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

// True when nothing holds FileName. A missing file is free; so is one that fails to
// open for any reason but sharing (the install itself then reports that).
function IsFileFree(const FileName: String): Boolean;
var
  H: Integer;
begin
  Result := True;
  if not FileExists(FileName) then
    Exit;
  H := CreateFileW(FileName, GENERIC_READ, 0, 0, OPEN_EXISTING, 0, 0);
  if H = INVALID_HANDLE then
    Result := DLLGetLastError() <> ERROR_SHARING_VIOLATION
  else
    CloseHandle(H);
end;

procedure WaitForFileFree(const FileName: String);
var
  Waited: Integer;
begin
  Waited := 0;
  while not IsFileFree(FileName) do
  begin
    if Waited >= FILE_FREE_WAIT_MS then
    begin
      Log('Still held after ' + IntToStr(Waited) + ' ms: ' + FileName + ' (left to Restart Manager)');
      Exit;
    end;
    if Waited = 0 then
      Log('Waiting for Windows to let go of ' + FileName);
    Sleep(FILE_FREE_POLL_MS);
    Waited := Waited + FILE_FREE_POLL_MS;
  end;
  if Waited > 0 then
    Log('Free after ' + IntToStr(Waited) + ' ms: ' + FileName);
end;

procedure StopApp();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{cmd}'), '/c taskkill /F /IM {#MyAppExeName} /T',
       '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  WaitForFileFree(ExpandConstant('{app}\{#MyAppExeName}'));
end;

{ ---------- disk space precheck ---------- }

function HasEnoughDiskSpace(): Boolean;
var
  FreeBytes, TotalBytes: Int64;
  FreeMB: Int64;
  Drive, Msg: String;
begin
  Result := True;
  Drive := ExtractFileDrive(ExpandConstant('{autopf}'));
  if Drive = '' then Exit;
  if not GetSpaceOnDisk64(Drive, FreeBytes, TotalBytes) then Exit;
  FreeMB := FreeBytes div 1048576;
  if FreeMB < MinDiskSpaceMb then
  begin
    Msg := 'Not enough free disk space on ' + Drive + #13#10 + #13#10 +
           '    Required:   ' + IntToStr(MinDiskSpaceMb) + ' MB' + #13#10 +
           '    Available:  ' + IntToStr(FreeMB) + ' MB' + #13#10 + #13#10 +
           'Free up some space on ' + Drive + ' and run this installer again.';
    MsgBox(Msg, mbCriticalError, MB_OK);
    Result := False;
  end;
end;

{ ---------- version compare / install-state detection ---------- }

// This installer is per-user only (PrivilegesRequired=lowest), so its own
// install lives in HKCU. Ported from the VasoGuard installer: the two scopes
// are looked up separately so an all-users copy (HKLM, from some earlier
// admin install) is treated as a conflict rather than as "the installed
// version" -- otherwise setup would lay a second copy beside it.
function FindInstall(Root: Integer; var Version, UninstallExe: String): Boolean;
begin
  Version := '';
  UninstallExe := '';
  Result := RegQueryStringValue(Root, UninstallRegKey, 'DisplayVersion', Version);
  if Result then
    RegQueryStringValue(Root, UninstallRegKey, 'UninstallString', UninstallExe);
end;

function CompareVersionParts(A, B: String): Integer;
var
  ai, bi, dot: Integer;
  pa, pb: String;
begin
  Result := 0;
  while (Length(A) > 0) or (Length(B) > 0) do
  begin
    dot := Pos('.', A);
    if dot > 0 then begin pa := Copy(A, 1, dot - 1); Delete(A, 1, dot); end
    else begin pa := A; A := ''; end;
    dot := Pos('.', B);
    if dot > 0 then begin pb := Copy(B, 1, dot - 1); Delete(B, 1, dot); end
    else begin pb := B; B := ''; end;
    ai := StrToIntDef(pa, 0);
    bi := StrToIntDef(pb, 0);
    if ai < bi then begin Result := -1; Exit; end;
    if ai > bi then begin Result :=  1; Exit; end;
  end;
end;

function InitializeSetup(): Boolean;
var
  Cmp, Choice, RC: Integer;
  Prompt: String;
  UninstExe, OtherVersion, Dummy: String;
begin
  Result := True;

  if not HasEnoughDiskSpace() then
  begin
    Result := False;
    Exit;
  end;

  // Never stack a per-user copy on top of an all-users one (VasoGuard pattern).
  if FindInstall(HKLM, OtherVersion, Dummy) then
  begin
    MsgBox('{#MyAppName} ' + OtherVersion + ' is already installed for all users of this computer.' + #13#10 + #13#10 +
           'This installer sets up {#MyAppName} just for your user account. To avoid two copies, ' +
           'uninstall the all-users copy first (Windows Settings > Apps > Installed apps), ' +
           'then run this installer again.',
           mbError, MB_OK);
    Result := False;
    Exit;
  end;

  FindInstall(HKCU, InstalledVersion, UninstExe);
  IsFreshInstall := (InstalledVersion = '');
  IsUpgrade := False; IsRepair := False; IsDowngrade := False;

  if not IsFreshInstall then
  begin
    Cmp := CompareVersionParts(InstalledVersion, '{#MyAppVersion}');
    if Cmp = 0 then
    begin
      // Exactly this version is installed: Repair, Remove, or Cancel (VasoGuard
      // pattern). A silent run (scripted reinstall) never prompts and repairs.
      IsRepair := True;
      if not WizardSilent() then
      begin
        Choice := TaskDialogMsgBox('{#MyAppName} {#MyAppVersion} is already installed',
          'Repair reinstalls every program file fresh from this installer. Use it if ' +
          'files were deleted or changed, or the app will not start.' + #13#10 + #13#10 +
          'Remove uninstalls {#MyAppName}. Your notes can be kept or deleted; the ' +
          'uninstaller asks.',
          mbConfirmation, MB_YESNOCANCEL, ['Repair', 'Remove', 'Cancel'], 0);
        if Choice = IDNO then
        begin
          // Hand off to the recorded uninstaller and close setup. The uninstaller
          // relaunches itself from temp, so there is nothing meaningful to wait on.
          if UninstExe <> '' then
            Exec(RemoveQuotes(UninstExe), '', '', SW_SHOW, ewNoWait, RC)
          else
            MsgBox('The uninstaller could not be found. Remove {#MyAppName} from ' +
                   'Windows Settings > Apps > Installed apps instead.', mbError, MB_OK);
          Result := False;
        end
        else if Choice <> IDYES then
          Result := False;
      end;
    end
    else if Cmp < 0 then
      IsUpgrade := True
    else
    begin
      Prompt :=
        'A newer version of {#MyAppName} is already installed.' + #13#10 + #13#10 +
        '    Currently installed:   ' + InstalledVersion + #13#10 +
        '    About to install:      {#MyAppVersion}  (older)' + #13#10 + #13#10 +
        'Your notes will be preserved regardless. Continue with the downgrade?';
      if MsgBox(Prompt, mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES then
        Result := False
      else
        IsDowngrade := True;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';

  // Kill a running tray instance before file copy so its .exe/.dll aren't locked.
  // Remember whether it was running so a silent upgrade can relaunch it after.
  AppWasRunning := IsAppRunning();
  if AppWasRunning then
    StopApp();

  // Fetch the .NET Desktop Runtime here rather than on a wizard page so silent
  // installs (/SILENT, /VERYSILENT) get it too -- PrepareToInstall always runs.
  if not IsDotNetInstalled then
  begin
    try
      DownloadTemporaryFile('{#DotNetInstallerUrl}',
        'windowsdesktop-runtime-win-x64.exe', '', nil);
    except
      Result :=
        'Could not download the .NET {#DotNetVersion} Desktop Runtime:' + #13#10 +
        GetExceptionMessage + #13#10 + #13#10 +
        'Check your internet connection and run this installer again.';
    end;
  end
  else
    Log('.NET {#DotNetVersion} Desktop Runtime already present -- skipping download.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  // Files are in place -- nudge Explorer to drop stale shortcut / taskbar icons.
  if CurStep = ssPostInstall then
    RefreshShellIcons();
end;

{ ---------- per-scenario Welcome / Finished captions ---------- }

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpWelcome then
  begin
    if IsFreshInstall then
    begin
      WizardForm.WelcomeLabel1.Caption := 'Welcome -- {#MyAppName} {#MyAppVersion} Setup';
      WizardForm.WelcomeLabel2.Caption :=
        '{#MyAppName} is a lightweight sticky-notes app that lives in your system tray. ' +
        'Your notes are plain markdown files, so Claude Code can read and write them too -- ' +
        'a note created in either place shows up in the other instantly.' + #13#10 + #13#10 +
        'This installer will:' + #13#10 +
        '   -  Install JL Notes to your user Program Files (no admin needed)' + #13#10 +
        '   -  Add Start Menu, and optional desktop / start-up shortcuts' + #13#10 +
        '   -  Fetch the .NET 10 Desktop Runtime automatically if it is missing' + #13#10 + #13#10 +
        'Your existing notes are never touched.' + #13#10 + #13#10 +
        'Click Next to continue, or Cancel to exit.';
    end
    else if IsRepair then
    begin
      WizardForm.WelcomeLabel1.Caption := 'Repair {#MyAppName} {#MyAppVersion}';
      WizardForm.WelcomeLabel2.Caption :=
        '{#MyAppName} {#MyAppVersion} is already installed.' + #13#10 + #13#10 +
        'This will reinstall it in place. Your notes and settings are left alone.' + #13#10 + #13#10 +
        'Click Next to continue, or Cancel to exit.';
    end
    else if IsUpgrade then
    begin
      WizardForm.WelcomeLabel1.Caption := 'Upgrading {#MyAppName}';
      WizardForm.WelcomeLabel2.Caption :=
        'You are about to upgrade {#MyAppName}.' + #13#10 + #13#10 +
        '    Currently installed:   ' + InstalledVersion + #13#10 +
        '    Upgrading to:          {#MyAppVersion}' + #13#10 + #13#10 +
        'Your notes are preserved. If JL Notes is running, it will be closed, ' +
        'updated, and you can relaunch it on the last page.' + #13#10 + #13#10 +
        'Click Next to continue, or Cancel to keep the current version.';
    end
    else if IsDowngrade then
    begin
      WizardForm.WelcomeLabel1.Caption := 'Downgrading {#MyAppName}';
      WizardForm.WelcomeLabel2.Caption :=
        'You are about to install an older version of {#MyAppName}.' + #13#10 + #13#10 +
        '    Currently installed:   ' + InstalledVersion + #13#10 +
        '    Reverting to:          {#MyAppVersion}  (older)' + #13#10 + #13#10 +
        'Your notes are preserved.' + #13#10 + #13#10 +
        'Click Next to continue, or Cancel to keep the current version.';
    end;
  end
  else if CurPageID = wpFinished then
  begin
    if IsFreshInstall then
    begin
      WizardForm.FinishedHeadingLabel.Caption := 'JL Notes is ready';
      WizardForm.FinishedLabel.Caption :=
        '{#MyAppName} {#MyAppVersion} has been installed.' + #13#10 + #13#10 +
        'Look for the JL Notes icon in your system tray (bottom-right of the taskbar). ' +
        'Click it to open the notes panel. Notes you create are saved as markdown files ' +
        'that Claude Code can pick up, in your user folder unless Settings moves them.';
    end
    else if IsUpgrade then
    begin
      WizardForm.FinishedHeadingLabel.Caption := 'Upgrade complete';
      WizardForm.FinishedLabel.Caption :=
        '{#MyAppName} was upgraded from ' + InstalledVersion + ' to {#MyAppVersion}. ' +
        'Your notes are unchanged.';
    end
    else if IsDowngrade then
    begin
      WizardForm.FinishedHeadingLabel.Caption := 'Downgrade complete';
      WizardForm.FinishedLabel.Caption :=
        '{#MyAppName} was reverted from ' + InstalledVersion + ' to {#MyAppVersion}. ' +
        'Your notes are unchanged.';
    end
    else if IsRepair then
    begin
      WizardForm.FinishedHeadingLabel.Caption := 'Repair complete';
      WizardForm.FinishedLabel.Caption :=
        '{#MyAppName} {#MyAppVersion} has been reinstalled. Your notes were not touched.';
    end;
  end;
end;

{ ---------- uninstall: protect the user's notes ---------- }

function InitializeUninstall(): Boolean;
var
  NotesDir, Prompt: String;
begin
  if IsAppRunning() then
    StopApp();

  WipeNotes := False;
  NotesDir := ExpandConstant('{%USERPROFILE%}') + NotesSubPath;

  // Silent uninstalls never prompt: notes are always kept (the safe default).
  if DirExists(NotesDir) and not UninstallSilent then
  begin
    Prompt :=
      'Also delete JL Notes'' folder on this PC?' + #13#10 + #13#10 +
      '    ' + NotesDir + #13#10 + #13#10 +
      'It holds this PC''s settings and the notes kept on this PC. Notes in a folder picked ' +
      'in Settings (a Dropbox folder, say) are never deleted here.' + #13#10 + #13#10 +
      'Click No to keep it (recommended) so a reinstall picks up right where you left off.';
    WipeNotes := (MsgBox(Prompt, mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES);
  end;
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  NotesDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if WipeNotes then
    begin
      NotesDir := ExpandConstant('{%USERPROFILE%}') + NotesSubPath;
      DelTree(NotesDir, True, True, True);
    end;
    // The Run value may have been written by the in-app Settings toggle rather
    // than the startupicon task, in which case uninsdeletevalue never recorded
    // it -- delete it unconditionally so no stale auto-start survives.
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'JLNotes');
    // Clear the removed shortcuts' icons from the shell cache too.
    RefreshShellIcons();
  end;
end;
