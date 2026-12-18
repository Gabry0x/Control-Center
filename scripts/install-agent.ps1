<#
.SYNOPSIS
  Installs the PC Control Center agent for the current user without the installer (developer setup).
.DESCRIPTION
  - Publishes the agent (requires .NET 8 SDK) or copies an already published folder (-From).
  - Registers a Scheduled Task that starts the agent at logon in the user's session (needed for the tray,
    launching applications and media keys — a Windows service cannot do these).
  - With -Firewall (admin): allows TCP 5287, UDP 5288 and UDP 6666/6667/7000 (Tuya search) on Private networks only,
    plus TCP 5287 from Tailscale addresses (100.64.0.0/10) for access from outside home.
  - With -GrantEqualizerApoAccess (admin): lets the current user write Equalizer APO's config folder.
#>
param(
    [string]$From,
    [switch]$Firewall,
    [switch]$GrantEqualizerApoAccess,
    [switch]$Uninstall
)
$ErrorActionPreference = "Stop"
$target = Join-Path $env:LOCALAPPDATA "Programs\PcControlCenter"
$exe = Join-Path $target "PcControlCenter.Agent.exe"
$task = "PC Control Center Agent"

function Test-Admin { ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) }

if ($Uninstall) {
    Unregister-ScheduledTask -TaskName $task -Confirm:$false -ErrorAction SilentlyContinue
    Get-Process PcControlCenter.Agent -ErrorAction SilentlyContinue | Stop-Process -Force
    Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Admin) { Get-NetFirewallRule -DisplayName "PC Control Center Agent*" -ErrorAction SilentlyContinue | Remove-NetFirewallRule }
    Write-Host "Uninstalled (data in $env:LOCALAPPDATA\PcControlCenter was kept)."; exit 0
}

if ($GrantEqualizerApoAccess) {
    if (-not (Test-Admin)) { throw "Run as administrator for -GrantEqualizerApoAccess" }
    $cfg = (Get-ItemProperty "HKLM:\SOFTWARE\EqualizerAPO" -ErrorAction SilentlyContinue).ConfigPath
    if (-not $cfg) { $cfg = Join-Path $env:ProgramFiles "EqualizerAPO\config" }
    if (-not (Test-Path $cfg)) { throw "Equalizer APO not found. Install it first." }
    icacls $cfg /grant "$($env:USERDOMAIN)\$($env:USERNAME):(OI)(CI)M" | Out-Null
    Write-Host "Write access granted on $cfg"
}

if (-not $From) {
    $repo = Join-Path $PSScriptRoot "..\windows-agent"
    $From = Join-Path $env:TEMP "pcc-agent-publish"
    dotnet publish (Join-Path $repo "src\PcControlCenter.Agent") -c Release -r win-x64 --self-contained true -p:WindowsDesktop=true -p:PublishSingleFile=true -o $From
}
Get-Process PcControlCenter.Agent -ErrorAction SilentlyContinue | Stop-Process -Force
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $From "*") $target -Recurse -Force

$action = New-ScheduledTaskAction -Execute $exe -WorkingDirectory $target
$trigger = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskName $task -Action $action -Trigger $trigger -Settings $settings -RunLevel Limited -Force | Out-Null

if ($Firewall) {
    if (-not (Test-Admin)) { throw "Run as administrator for -Firewall" }
    New-NetFirewallRule -DisplayName "PC Control Center Agent (TCP)" -Direction Inbound -Protocol TCP -LocalPort 5287 -Profile Private -Program $exe -Action Allow | Out-Null
    New-NetFirewallRule -DisplayName "PC Control Center Agent (discovery)" -Direction Inbound -Protocol UDP -LocalPort 5288 -Profile Private -Program $exe -Action Allow | Out-Null
    New-NetFirewallRule -DisplayName "PC Control Center Agent (smart home)" -Direction Inbound -Protocol UDP -LocalPort 6666,6667,7000 -Profile Private -Program $exe -Action Allow | Out-Null
    # Access from outside home: Tailscale addresses only (the agent refuses them until the tray switch is on).
    New-NetFirewallRule -DisplayName "PC Control Center Agent (Tailscale)" -Direction Inbound -Protocol TCP -LocalPort 5287 -RemoteAddress 100.64.0.0/10 -Profile Any -Program $exe -Action Allow | Out-Null
}

Start-Process $exe -WorkingDirectory $target
Write-Host "Installed to $target and started. Double-click the tray icon to show the pairing QR code."
