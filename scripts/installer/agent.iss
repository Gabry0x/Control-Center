; Inno Setup script for the Windows agent. Built by .github/workflows/release.yml:
;   iscc /DAppVersion=1.0.0 /DSourceDir=...\publish\agent scripts\installer\agent.iss
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{6C7A3E2B-5D8F-4A51-9E0B-0C0000000001}
AppName=PC Control Center Agent
AppVersion={#AppVersion}
AppPublisher=PC Control Center
DefaultDirName={autopf}\PC Control Center Agent
DisableProgramGroupPage=yes
OutputBaseFilename=PcControlCenter-Agent-Setup-{#AppVersion}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
MinVersion=10.0.17763
Compression=lzma2
SolidCompression=yes
UninstallDisplayIcon={app}\PcControlCenter.Agent.exe
; App icon "Nucleo Aurora" (built by scripts/icon/make_icons.py). Paths are relative to this script.
SetupIconFile=..\..\windows-agent\src\PcControlCenter.Agent\Desktop\app.ico
WizardImageFile=wizard-image.bmp,wizard-image-2x.bmp
WizardSmallImageFile=wizard-small.bmp,wizard-small-2x.bmp
; The agent is closed by PrepareToInstall below, so no "close applications" page (it would stop a silent update).
CloseApplications=no

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Run]
; Firewall: allow only on Private networks (LAN). Never on Public profiles. Old rules are removed first so updates do not pile them up.
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC Control Center Agent (TCP)"""; Flags: runhidden
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC Control Center Agent (discovery)"""; Flags: runhidden
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC Control Center Agent (smart home)"""; Flags: runhidden
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC Control Center Agent (Tailscale)"""; Flags: runhidden
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""PC Control Center Agent (TCP)"" dir=in action=allow protocol=TCP localport=5287 profile=private program=""{app}\PcControlCenter.Agent.exe"""; Flags: runhidden
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""PC Control Center Agent (discovery)"" dir=in action=allow protocol=UDP localport=5288 profile=private program=""{app}\PcControlCenter.Agent.exe"""; Flags: runhidden
; Smart home: Smart Life/Tuya devices announce themselves with UDP broadcasts on these ports (LAN search only).
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""PC Control Center Agent (smart home)"" dir=in action=allow protocol=UDP localport=6666,6667,7000 profile=private program=""{app}\PcControlCenter.Agent.exe"""; Flags: runhidden
; Access from outside home: only from Tailscale addresses (the user's own private VPN), whatever profile Windows gives
; the Tailscale adapter. The agent itself still refuses them until "Access from outside home" is switched on in the tray.
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""PC Control Center Agent (Tailscale)"" dir=in action=allow protocol=TCP localport=5287 remoteip=100.64.0.0/10 profile=any program=""{app}\PcControlCenter.Agent.exe"""; Flags: runhidden
; Start at logon in the user's session (a Windows service could not show the tray or launch apps on the desktop).
Filename: "schtasks"; Parameters: "/Create /F /SC ONLOGON /RL LIMITED /TN ""PC Control Center Agent"" /TR ""\""{app}\PcControlCenter.Agent.exe\"""""; Flags: runhidden
Filename: "{app}\PcControlCenter.Agent.exe"; Description: "Start PC Control Center Agent"; Flags: nowait postinstall skipifsilent runasoriginaluser
; Automatic update (the agent runs this installer with /VERYSILENT): start the new agent again by itself.
Filename: "{app}\PcControlCenter.Agent.exe"; Flags: nowait runasoriginaluser; Check: WizardSilent

[UninstallRun]
Filename: "schtasks"; Parameters: "/Delete /F /TN ""PC Control Center Agent"""; Flags: runhidden; RunOnceId: "task"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC Control Center Agent (TCP)"""; Flags: runhidden; RunOnceId: "fw1"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC Control Center Agent (discovery)"""; Flags: runhidden; RunOnceId: "fw2"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC Control Center Agent (smart home)"""; Flags: runhidden; RunOnceId: "fw3"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC Control Center Agent (Tailscale)"""; Flags: runhidden; RunOnceId: "fw4"
Filename: "taskkill"; Parameters: "/IM PcControlCenter.Agent.exe /F"; Flags: runhidden; RunOnceId: "kill"

[Code]
// The running agent locks its executable: close it before copying the new files (settings in %LOCALAPPDATA% are kept).
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM PcControlCenter.Agent.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(800);
  Result := '';
end;
