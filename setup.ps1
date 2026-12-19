# Used by Install.cmd / Uninstall.cmd.
#   -Install    copy PadRelay.exe to %LOCALAPPDATA%\PadRelay, start it with Windows, start it now
#   -Uninstall  stop it, remove the autostart, the copied exe and its settings
param([switch]$Install, [switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$AppDir = Join-Path $env:LOCALAPPDATA 'PadRelay'
$Link   = Join-Path ([Environment]::GetFolderPath('Startup')) 'PadRelay.lnk'

Get-Process PadRelay -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500   # let Windows release the exe before overwriting/deleting it

if ($Install) {
    New-Item -ItemType Directory -Force $AppDir | Out-Null
    Copy-Item (Join-Path $PSScriptRoot 'PadRelay.exe') $AppDir -Force
    $ini = Join-Path $PSScriptRoot "padrelay.ini"
    if ((Test-Path $ini) -and -not (Test-Path (Join-Path $AppDir "padrelay.ini"))) { Copy-Item $ini $AppDir }   # keep settings you already have
    $s = (New-Object -ComObject WScript.Shell).CreateShortcut($Link)
    $s.TargetPath = Join-Path $AppDir 'PadRelay.exe'; $s.Save()
    Start-Process (Join-Path $AppDir 'PadRelay.exe')
    Write-Host 'Installed. Look for the gamepad icon in the tray (maybe under ^). It starts with Windows.' -ForegroundColor Green
} elseif ($Uninstall) {
    Remove-Item $Link, $AppDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'Removed. PadRelay is uninstalled and your extra buttons do nothing on Windows again.' -ForegroundColor Green
}
