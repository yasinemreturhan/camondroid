#define Root "..\.."
[Setup]
AppId={{7D1E6F0A-3B52-4C1D-8E64-2A9F5B7C0D31}
AppName=Telekadraj
AppVersion=1.2.0
AppPublisher=Telekadraj
DefaultDirName={autopf}\Telekadraj
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#Root}\dist
OutputBaseFilename=Telekadraj-Setup
SetupIconFile={#Root}\windows\Telekadraj\telekadraj.ico
UninstallDisplayIcon={app}\Telekadraj.exe
Compression=lzma2/max
SolidCompression=yes
LZMAUseSeparateProcess=yes
LZMANumBlockThreads=4
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#Root}\build\publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "{#Root}\LICENSE"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Root}\LICENSES\GPL-2.0.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Root}\THIRD_PARTY_NOTICES.md"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Root}\build\native\x64\telekadraj-camera.dll"; DestDir: "{app}\camera\x64"; Flags: ignoreversion regserver 64bit restartreplace uninsrestartdelete
Source: "{#Root}\build\native\x86\telekadraj-camera.dll"; DestDir: "{app}\camera\x86"; Flags: ignoreversion regserver 32bit restartreplace uninsrestartdelete
Source: "{#Root}\build\native\obs\telekadraj.dll"; DestDir: "{commonappdata}\obs-studio\plugins\telekadraj\bin\64bit"; Flags: ignoreversion restartreplace uninsrestartdelete
Source: "{#Root}\windows\native\locale\*"; DestDir: "{commonappdata}\obs-studio\plugins\telekadraj\data\locale"; Flags: ignoreversion
Source: "{#Root}\build\MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\Telekadraj"; Filename: "{app}\Telekadraj.exe"
Name: "{autodesktop}\Telekadraj"; Filename: "{app}\Telekadraj.exe"

[Run]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=Telekadraj"; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=Telekadraj dir=in action=allow protocol=TCP localport=45820 remoteip=LocalSubnet program=""{app}\Telekadraj.exe"""; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=Telekadraj dir=in action=allow protocol=UDP localport=45820 remoteip=LocalSubnet program=""{app}\Telekadraj.exe"""; Flags: runhidden
Filename: "{app}\Telekadraj.exe"; Description: "Telekadraj"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=Telekadraj"; Flags: runhidden; RunOnceId: "firewall"

[Code]
const WebView = 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function HasWebView: Boolean;
var v: String;
begin
  Result := (RegQueryStringValue(HKLM32, WebView, 'pv', v) or RegQueryStringValue(HKCU, WebView, 'pv', v)) and (v <> '') and (v <> '0.0.0.0');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var code: Integer;
begin
  Result := '';
  // Versions before 1.1 were called PhoneCam and use the same port and camera IDs.
  if FileExists(ExpandConstant('{autopf}\PhoneCam\unins000.exe')) then
    Exec(ExpandConstant('{autopf}\PhoneCam\unins000.exe'), '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, code);
  if HasWebView then exit;
  ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
  if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, code) or not HasWebView then
    Result := 'Microsoft Edge WebView2 kurulamadı. İnternet bağlantısını denetleyip yeniden deneyin. / Could not install Microsoft Edge WebView2. Check the internet connection and try again.';
end;
