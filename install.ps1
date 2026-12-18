<#
  Installs Dynamic Island and Dock for Desktop for the current user (no admin needed).

  One-liner:
    irm https://raw.githubusercontent.com/codedbyhassan/dynamic-island-and-dock-for-desktop/main/install.ps1 | iex

  From a downloaded copy:
    .\install.ps1                 # latest release from GitHub
    .\install.ps1 -Zip .\IslandDock-win-x64.zip   # a zip you already have
    .\install.ps1 -NoStart        # don't launch it afterwards
#>
param(
    [string]$Zip,
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$Repo     = 'codedbyhassan/dynamic-island-and-dock-for-desktop'
$Dir      = Join-Path $env:LOCALAPPDATA 'Programs\IslandDock'
$StartDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'Island & Dock'

if ([Environment]::OSVersion.Version.Build -lt 19041) { throw 'Windows 10 version 2004 (build 19041) or newer is required.' }
if (-not [Environment]::Is64BitOperatingSystem) { throw 'A 64-bit Windows is required.' }

Write-Host 'Dynamic Island and Dock for Desktop - installer' -ForegroundColor Cyan

# 1. Get the release zip
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('IslandDock-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $tmp | Out-Null
try {
    if (-not $Zip) {
        Write-Host 'Finding the latest release...'
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $rel = Invoke-RestMethod -UseBasicParsing -Headers @{ 'User-Agent' = 'IslandDock-installer' } "https://api.github.com/repos/$Repo/releases/latest"
        $asset = $rel.assets | Where-Object { $_.name -like '*win-x64.zip' } | Select-Object -First 1
        if (-not $asset) { throw "No win-x64 zip found in release $($rel.tag_name)." }
        $Zip = Join-Path $tmp $asset.name
        Write-Host "Downloading $($asset.name) ($([Math]::Round($asset.size / 1MB, 1)) MB, $($rel.tag_name))..."
        Invoke-WebRequest -UseBasicParsing -Headers @{ 'User-Agent' = 'IslandDock-installer' } $asset.browser_download_url -OutFile $Zip
    }

    # 2. Stop a running copy, then replace the files
    Get-Process Island -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Dir*" } | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    if (Test-Path $Dir) { Remove-Item $Dir -Recurse -Force }
    New-Item -ItemType Directory $Dir -Force | Out-Null
    Write-Host "Installing to $Dir..."
    Expand-Archive -Path $Zip -DestinationPath $Dir -Force
    # If the zip had a single top folder, flatten it
    $inner = Get-ChildItem $Dir
    if ($inner.Count -eq 1 -and $inner[0].PSIsContainer) {
        Get-ChildItem $inner[0].FullName -Force | Move-Item -Destination $Dir
        Remove-Item $inner[0].FullName -Recurse -Force
    }
    $exe = Join-Path $Dir 'Island.exe'
    if (-not (Test-Path $exe)) { throw 'Island.exe was not found in the zip.' }
    Get-ChildItem $Dir -Recurse | Unblock-File

    # Keep a copy of the uninstaller next to the app
    $un = Join-Path $Dir 'uninstall.ps1'
    if (-not (Test-Path $un)) {
        try { Invoke-WebRequest -UseBasicParsing "https://raw.githubusercontent.com/$Repo/main/uninstall.ps1" -OutFile $un } catch { }
    }

    # 3. Start Menu shortcuts
    New-Item -ItemType Directory $StartDir -Force | Out-Null
    $sh = New-Object -ComObject WScript.Shell
    $l = $sh.CreateShortcut((Join-Path $StartDir 'Island & Dock.lnk'))
    $l.TargetPath = $exe; $l.WorkingDirectory = $Dir; $l.Description = 'Dynamic Island and Dock for Desktop'; $l.Save()
    $l = $sh.CreateShortcut((Join-Path $StartDir 'Restore Windows taskbar.lnk'))
    $l.TargetPath = $exe; $l.Arguments = '--restore-taskbar'; $l.WorkingDirectory = $Dir
    $l.Description = 'Bring back the normal Windows taskbar'; $l.IconLocation = "$env:SystemRoot\explorer.exe,0"; $l.Save()
    if (Test-Path $un) {
        $l = $sh.CreateShortcut((Join-Path $StartDir 'Uninstall Island & Dock.lnk'))
        $l.TargetPath = 'powershell.exe'; $l.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$un`""; $l.Save()
    }

    # 4. Add/Remove Programs entry (per-user)
    $arp = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\IslandDock'
    New-Item $arp -Force | Out-Null
    $ver = (Get-Item $exe).VersionInfo.ProductVersion
    Set-ItemProperty $arp -Name DisplayName -Value 'Dynamic Island and Dock for Desktop'
    Set-ItemProperty $arp -Name DisplayVersion -Value ($ver -replace '\+.*$', '')
    Set-ItemProperty $arp -Name Publisher -Value 'codedbyhassan'
    Set-ItemProperty $arp -Name DisplayIcon -Value $exe
    Set-ItemProperty $arp -Name InstallLocation -Value $Dir
    Set-ItemProperty $arp -Name URLInfoAbout -Value "https://github.com/$Repo"
    Set-ItemProperty $arp -Name UninstallString -Value "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$un`""
    Set-ItemProperty $arp -Name NoModify -Value 1 -Type DWord
    Set-ItemProperty $arp -Name NoRepair -Value 1 -Type DWord

    Write-Host 'Installed.' -ForegroundColor Green
    Write-Host 'If the Windows taskbar is ever missing, run "Restore Windows taskbar" from Start.'
    if (-not $NoStart) { Start-Process $exe -WorkingDirectory $Dir }
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
