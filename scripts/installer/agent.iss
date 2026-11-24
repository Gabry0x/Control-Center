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

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Run]
; Firewall: allow only on Private networks (LAN). Never on Public profiles.
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""PC Control Center Agent (TCP)"" dir=in action=allow protocol=TCP localport=5287 profile=private program=""{app}\PcControlCenter.Agent.exe"""; Flags: runhidden
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""PC Control Center Agent (discovery)"" dir=in action=allow protocol=UDP localport=5288 profile=private program=""{app}\PcControlCenter.Agent.exe"""; Flags: runhidden
; Start at logon in the user's session (a Windows service could not show the tray or launch apps on the desktop).
Filename: "schtasks"; Parameters: "/Create /F /SC ONLOGON /RL LIMITED /TN ""PC Control Center Agent"" /TR ""\""{app}\PcControlCenter.Agent.exe\"""""; Flags: runhidden
Filename: "{app}\PcControlCenter.Agent.exe"; Description: "Start PC Control Center Agent"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "schtasks"; Parameters: "/Delete /F /TN ""PC Control Center Agent"""; Flags: runhidden; RunOnceId: "task"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC Control Center Agent (TCP)"""; Flags: runhidden; RunOnceId: "fw1"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC Control Center Agent (discovery)"""; Flags: runhidden; RunOnceId: "fw2"
Filename: "taskkill"; Parameters: "/IM PcControlCenter.Agent.exe /F"; Flags: runhidden; RunOnceId: "kill"
