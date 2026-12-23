#define Root "..\.."
[Setup]
AppId={{C2C9E0B4-5C0B-4E0E-9B5B-0E3C3C0B7A11}
AppName=PhoneCam
AppVersion=1.0.1
AppPublisher=PhoneCam
DefaultDirName={autopf}\PhoneCam
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#Root}\dist
OutputBaseFilename=PhoneCam-Setup
SetupIconFile={#Root}\windows\PhoneCam\phonecam.ico
UninstallDisplayIcon={app}\PhoneCam.exe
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
Source: "{#Root}\build\native\x64\phonecam-camera.dll"; DestDir: "{app}\camera\x64"; Flags: ignoreversion regserver 64bit restartreplace uninsrestartdelete
Source: "{#Root}\build\native\x86\phonecam-camera.dll"; DestDir: "{app}\camera\x86"; Flags: ignoreversion regserver 32bit restartreplace uninsrestartdelete
Source: "{#Root}\build\native\obs\phonecam.dll"; DestDir: "{commonappdata}\obs-studio\plugins\phonecam\bin\64bit"; Flags: ignoreversion restartreplace uninsrestartdelete
Source: "{#Root}\windows\native\locale\*"; DestDir: "{commonappdata}\obs-studio\plugins\phonecam\data\locale"; Flags: ignoreversion
Source: "{#Root}\build\MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\PhoneCam"; Filename: "{app}\PhoneCam.exe"
Name: "{autodesktop}\PhoneCam"; Filename: "{app}\PhoneCam.exe"

[Run]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=PhoneCam"; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=PhoneCam dir=in action=allow protocol=TCP localport=45820 remoteip=LocalSubnet program=""{app}\PhoneCam.exe"""; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=PhoneCam dir=in action=allow protocol=UDP localport=45820 remoteip=LocalSubnet program=""{app}\PhoneCam.exe"""; Flags: runhidden
Filename: "{app}\PhoneCam.exe"; Description: "PhoneCam"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=PhoneCam"; Flags: runhidden; RunOnceId: "firewall"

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
  if HasWebView then exit;
  ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
  if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, code) or not HasWebView then
    Result := 'Microsoft Edge WebView2 kurulamadı. İnternet bağlantısını denetleyip yeniden deneyin. / Could not install Microsoft Edge WebView2. Check the internet connection and try again.';
end;
