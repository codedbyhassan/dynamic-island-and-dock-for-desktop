<#
  Removes Dynamic Island and Dock for Desktop and puts Windows back the way it was.

    irm https://raw.githubusercontent.com/codedbyhassan/dynamic-island-and-dock-for-desktop/main/uninstall.ps1 | iex
    .\uninstall.ps1 -KeepSettings     # keep %APPDATA%\IslandDock
#>
param([switch]$KeepSettings)

$ErrorActionPreference = 'Continue'
$Dir      = Join-Path $env:LOCALAPPDATA 'Programs\IslandDock'
$StartDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'Island & Dock'
$Data     = Join-Path $env:APPDATA 'IslandDock'
$exe      = Join-Path $Dir 'Island.exe'

Write-Host 'Uninstalling Dynamic Island and Dock for Desktop...' -ForegroundColor Cyan

# 1. Stop the app and bring back the Windows taskbar
Get-Process Island -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
if (Test-Path $exe) {
    Start-Process $exe -ArgumentList '--restore-taskbar' -Wait
    # put Windows' own folder, drive and desktop icons back (asks for admin only if the PC-wide icons were changed)
    Start-Process $exe -ArgumentList '--windows-icons', 'restore' -Wait
    # folders open in File Explorer again
    Start-Process $exe -ArgumentList '--files-integration', 'off' -Wait
}

# 2. Give apps their Windows notification banners back
$settingsFile = Join-Path $Data 'settings.json'
if (Test-Path $settingsFile) {
    try {
        $s = Get-Content $settingsFile -Raw | ConvertFrom-Json
        foreach ($aumid in @($s.QuietedApps)) {
            if ($aumid) { Remove-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\$aumid" -Name ShowBanner -ErrorAction SilentlyContinue }
        }
    } catch { }
}

# 3. Start with Windows, shortcuts, Add/Remove Programs entry
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name IslandDock -ErrorAction SilentlyContinue
# the no-startup-delay setting, only if the app added it
$ser = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize'
if ((Get-ItemProperty $ser -ErrorAction SilentlyContinue).IslandDockSet -eq 1) {
    Remove-ItemProperty $ser -Name StartupDelayInMSec, WaitForIdleState, IslandDockSet -ErrorAction SilentlyContinue
}
Remove-Item $StartDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\IslandDock' -Recurse -Force -ErrorAction SilentlyContinue

# 4. Files
if (-not $KeepSettings) { Remove-Item $Data -Recurse -Force -ErrorAction SilentlyContinue }
# The uninstaller may be running from inside $Dir, so remove that folder after this script exits
Start-Process cmd.exe -WindowStyle Hidden -ArgumentList "/c timeout /t 2 >nul & rmdir /s /q `"$Dir`""

Write-Host 'Done. The Windows taskbar is back.' -ForegroundColor Green
Write-Host 'Note: VLC''s web remote setting (if you turned it on) stays; a backup of your old VLC settings is at %APPDATA%\vlc\vlcrc.island-backup.'
