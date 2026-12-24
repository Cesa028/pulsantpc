; Installer di PulsantPC, Inno Setup 6. Lo compila installer/build.py, che passa versione e cartelle.
#define AppName "PulsantPC"
#define AppExe "PulsantPC.exe"

[Setup]
AppId={{7D1E6C52-3B0A-4C1B-9F59-2A6B7E0D41C8}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Cesa028
AppCopyright=© 2026 Cesa028, licenza MIT
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
; Solo per l'utente, senza amministratore: lo chiede soltanto VB-CABLE, se lo si vuole
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
LicenseFile=..\LICENSE.txt
SetupIconFile=..\host\PulsantPC.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
WizardSizePercent=110
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=no
OutputDir={#OutDir}
OutputBaseFilename=PulsantPC-Setup-{#AppVersion}

[Languages]
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; Via i file della versione precedente: suoni e telefoni stanno in %APPDATA% e non si toccano
Type: filesandordirs; Name: "{app}\licenses"
Type: files; Name: "{app}\*.dll"

[Files]
Source: "{#SrcDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Pacchetto originale di VB-Audio, intatto
Source: "{#CableDir}\*"; DestDir: "{app}\VB-CABLE"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; Dopo un aggiornamento chiesto dal programma, il programma si riapre
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: Riapri

[Code]
var
  Cavo: TInputOptionWizardPage;
  CavoInstallato: Boolean;

{ Cerca il dispositivo: la voce del servizio resta anche dopo la disinstallazione }
function CavoPresente: Boolean;
var
  Radice, Id: String;
  Gruppi, Dispositivi: TArrayOfString;
  G, D: Integer;
begin
  Result := False;
  Radice := 'SYSTEM\CurrentControlSet\Enum\ROOT';
  if not RegGetSubkeyNames(HKLM, Radice, Gruppi) then Exit;
  for G := 0 to GetArrayLength(Gruppi) - 1 do
    if RegGetSubkeyNames(HKLM, Radice + '\' + Gruppi[G], Dispositivi) then
      for D := 0 to GetArrayLength(Dispositivi) - 1 do
        if RegQueryMultiStringValue(HKLM, Radice + '\' + Gruppi[G] + '\' + Dispositivi[D], 'HardwareID', Id) and
           (Pos('VBAUDIOVACWDM', Uppercase(Id)) > 0) then
          Result := True;
end;

function Riapri: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RIAPRI|1}') = '1');
end;

procedure ApriSito(Sender: TObject);
var
  Codice: Integer;
begin
  ShellExec('open', 'https://www.vb-cable.com', '', '', SW_SHOWNORMAL, ewNoWait, Codice);
end;

procedure InitializeWizard;
var
  Sito: TNewStaticText;
begin
  Cavo := CreateInputOptionPage(wpSelectTasks, 'Suoni su Discord e nei giochi',
    'Vuoi che gli altri sentano i tuoi suoni?',
    'Serve un microfono virtuale. Lo aggiunge VB-CABLE, un programma di VB-Audio incluso qui senza modifiche.' + #13#10#13#10 +
    'VB-CABLE è donationware: se ti è utile, puoi fare una donazione al suo autore.' + #13#10#13#10 +
    'Windows chiederà la conferma dell''amministratore. Nella finestra di VB-CABLE premi «Install Driver»; alla fine va riavviato il PC.',
    False, False);
  Cavo.Add('Installa anche VB-CABLE');
  Cavo.Values[0] := True;
  Sito := TNewStaticText.Create(Cavo);
  Sito.Parent := Cavo.Surface;
  Sito.Caption := 'www.vb-cable.com';
  Sito.Font.Color := $D96800;
  Sito.Font.Style := [fsUnderline];
  Sito.Cursor := crHand;
  Sito.Top := Cavo.SurfaceHeight - ScaleY(20);
  Sito.OnClick := @ApriSito;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = Cavo.ID) and CavoPresente;
end;

{ Il programma aperto si chiude da solo, salvando }
procedure Chiudi;
var
  Codice: Integer;
begin
  if FileExists(ExpandConstant('{app}\{#AppExe}')) then
  begin
    Exec(ExpandConstant('{app}\{#AppExe}'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Codice);
    Sleep(1000);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Chiudi;
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Codice: Integer;
begin
  if (CurStep <> ssPostInstall) or WizardSilent or CavoPresente or not Cavo.Values[0] then Exit;
  WizardForm.StatusLabel.Caption := 'VB-CABLE: conferma e premi «Install Driver»...';
  if ShellExec('runas', ExpandConstant('{app}\VB-CABLE\VBCABLE_Setup_x64.exe'), '', ExpandConstant('{app}\VB-CABLE'), SW_SHOWNORMAL, ewWaitUntilTerminated, Codice) then
    CavoInstallato := CavoPresente;
  if not CavoInstallato then
    MsgBox('VB-CABLE non è stato installato. PulsantPC funziona lo stesso: puoi aggiungerlo dopo, da Suoni, «Uscita e Discord».', mbInformation, MB_OK);
end;

function NeedRestart: Boolean;
begin
  Result := CavoInstallato;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    Chiudi;
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#AppName}');
  end;
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent and DirExists(ExpandConstant('{userappdata}\{#AppName}')) then
    if MsgBox('Vuoi eliminare anche i suoni, i telefoni collegati e le impostazioni?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{userappdata}\{#AppName}'), True, True, True);
end;
