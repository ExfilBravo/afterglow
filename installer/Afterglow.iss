; Afterglow - Inno Setup 6 script. Build it with installer\build.ps1.
; Settings and saved looks live in %APPDATA%\Afterglow. Installing and upgrading never touch them.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define Model "Qwen3.5-4B-Q4_K_M.gguf"
#define ModelBytes "3032091584"
; /DOnline makes the small setup, which downloads the AI model only if it is ticked. Pinned to one revision and checked.
#define ModelUrl "https://huggingface.co/ggml-org/Qwen3.5-4B-GGUF/resolve/8d43d974efc48399cb58957ad49c8b26bf5a109c/" + Model
#define ModelHash "217002fa8008ef4fc6d548353a3aebef055a96e6ff8e0e2c0953ef8254a89c14"
; /DTest makes a harmless copy under another name, to try installing and removing.
#ifdef Test
  #define AppName "Afterglow test"
  #define Id "{{B0B3F6E2-3C0B-4B57-9C0E-6E1B7C6A7E57}"
#else
  #define AppName "Afterglow"
  #define Id "{{6A0C8B1E-52E4-4C0D-9E0A-3F7B1D2C9A41}"
#endif

#ifdef Online
  #define AiText "Offline AI: type a look in words (optional, downloads 3 GB once)"
#else
  #define AiText "Offline AI: type a look in words (optional, nothing goes online)"
#endif

[Setup]
; Never change AppId: upgrades and the uninstaller find the install by it.
AppId={#Id}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Afterglow
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup
; For this user only: no administrator prompt.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
SetupIconFile=..\src\App\Afterglow.ico
UninstallDisplayIcon={app}\Afterglow.exe
UninstallDisplayName={#AppName}
WizardStyle=modern dynamic
; [Code] closes a running Afterglow itself, so the keyboard gets its own lighting back.
CloseApplications=no
Compression=lzma2/max
SolidCompression=no
OutputDir=out
#ifdef Online
OutputBaseFilename={#StringChange(AppName, " ", "-")}-Setup-{#AppVersion}
#else
OutputBaseFilename={#StringChange(AppName, " ", "-")}-Setup-{#AppVersion}-with-AI
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Types]
Name: "full"; Description: "Everything"
Name: "custom"; Description: "Choose"; Flags: iscustom

[Components]
Name: "main"; Description: "Afterglow"; Types: full custom; Flags: fixed
Name: "ai"; Description: "{#AiText}"; Types: full

[Tasks]
Name: "startup"; Description: "Start with Windows"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "app\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: main
Source: "Licences.txt"; DestDir: "{app}"; Flags: ignoreversion; Components: main
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion; Components: main
; Only what llama-server.exe needs.
Source: "..\ai\runtime\*"; DestDir: "{app}\ai\runtime"; Excludes: "*.exe,*-impl.dll,ggml-rpc.dll"; Flags: ignoreversion recursesubdirs; Components: ai
Source: "..\ai\runtime\llama-server.exe"; DestDir: "{app}\ai\runtime"; Flags: ignoreversion; Components: ai
Source: "..\ai\runtime\llama-server-impl.dll"; DestDir: "{app}\ai\runtime"; Flags: ignoreversion; Components: ai
; Already packed tight, and left alone by upgrades when it's the same.
#ifdef Online
Source: "{#ModelUrl}"; DestDir: "{app}\ai"; DestName: "{#Model}"; ExternalSize: {#ModelBytes}; Hash: "{#ModelHash}"; Flags: external download ignoreversion; Components: ai; Check: ModelNeeded
#else
Source: "..\ai\{#Model}"; DestDir: "{app}\ai"; Flags: ignoreversion nocompression; Components: ai; Check: ModelNeeded
#endif

[InstallDelete]
; Unticking the AI in a later setup takes it off again.
Type: filesandordirs; Name: "{app}\ai"; Check: not WizardIsComponentSelected('ai')

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\Afterglow.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\Afterglow.exe"; Tasks: desktopicon

[Registry]
; The same entry as "Start with Windows" in Settings.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\Afterglow.exe"" --tray"; Tasks: startup

[Run]
Filename: "{app}\Afterglow.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  AsusKey = 'SYSTEM\CurrentControlSet\Services\LightingService';

function OpenEvent(Access: DWORD; Inherit: BOOL; Name: String): THandle; external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): BOOL; external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Event: THandle): BOOL; external 'CloseHandle@kernel32.dll stdcall';

function ModelNeeded: Boolean;
var
  Size: Int64;
begin
  Result := not (FileSize64(ExpandConstant('{app}\ai\{#Model}'), Size) and (Size = {#ModelBytes}));
end;

// Asks a running Afterglow to quit and waits for it. False if it is still there after 15 seconds.
function QuitAfterglow: Boolean;
var
  Event: THandle;
  I: Integer;
begin
  Event := OpenEvent(2, False, 'Local\Afterglow.Quit');
  if Event <> 0 then
  begin
    SetEvent(Event);
    CloseHandle(Event);
  end;
  I := 0;
  while CheckForMutexes('Local\Afterglow.Single') and (I < 60) do
  begin
    Sleep(250);
    I := I + 1;
  end;
  Sleep(500);
  Result := not CheckForMutexes('Local\Afterglow.Single');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if not QuitAfterglow then
    Result := 'Afterglow is still running. Quit it from its icon by the clock, then try again.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  // Unticking the box also removes an entry made earlier.
  if (CurStep = ssPostInstall) and not WizardIsTaskSelected('startup') then
    RegDeleteValue(HKCU, RunKey, '{#AppName}');
end;

function InitializeUninstall: Boolean;
begin
  Result := QuitAfterglow;
  if not Result then
    SuppressibleMsgBox('Afterglow is still running. Quit it from its icon by the clock, then try again.', mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Entry: String;
  Start: Cardinal;
  Code: Integer;
begin
  if Step <> usUninstall then exit;
  if RegQueryStringValue(HKCU, RunKey, '{#AppName}', Entry) and (Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Entry)) > 0) then
    RegDeleteValue(HKCU, RunKey, '{#AppName}');
#ifndef Test
  // The RAM helper sits in Program Files, so Windows asks for permission to take it away.
  if DirExists(ExpandConstant('{commonpf64}\Afterglow RAM helper')) then
    ShellExec('runas', ExpandConstant('{app}\ram\Afterglow.RamHelper.exe'), '--uninstall', '', SW_HIDE, ewWaitUntilTerminated, Code);
  if RegQueryDWordValue(HKLM, AsusKey, 'Start', Start) and (Start = 4) then
    if SuppressibleMsgBox('Armoury Crate''s lighting is turned off. Turn it back on?', mbConfirmation, MB_YESNO, IDNO) = IDYES then
      ShellExec('runas', ExpandConstant('{sys}\cmd.exe'), '/c sc config LightingService start= auto && sc start LightingService', '', SW_HIDE, ewWaitUntilTerminated, Code);
  if SuppressibleMsgBox('Remove your saved looks and settings too?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
    DelTree(ExpandConstant('{userappdata}\Afterglow'), True, True, True);
#endif
end;
