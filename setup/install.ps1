# Installs Taktwerk for the signed-in user. Does not need admin rights.
param(
    [string]$Target    = (Join-Path $env:LOCALAPPDATA 'Programs\Taktwerk'),
    [string]$Desktop   = [Environment]::GetFolderPath('Desktop'),
    [string]$StartMenu = [Environment]::GetFolderPath('Programs'),
    [string]$RegKey    = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Taktwerk'
)
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\bin\Taktwerk.exe'
if (-not (Test-Path $source)) { Write-Host 'bin\Taktwerk.exe is missing. Please run build.cmd first.'; exit 1 }

New-Item -ItemType Directory -Force $Target | Out-Null
$exe = Join-Path $Target 'Taktwerk.exe'
try { Copy-Item $source $exe -Force }
catch [IO.IOException] { Write-Host 'Taktwerk is still open. Please close it and install again.'; exit 1 }
Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') $Target -Force

$shell = New-Object -ComObject WScript.Shell
foreach ($folder in $Desktop, $StartMenu) {
    $path = Join-Path $folder 'Taktwerk.lnk'
    $link = $shell.CreateShortcut($path)
    $link.TargetPath = $exe
    $link.WorkingDirectory = $Target
    $link.Description = 'Adjust Windows for games'
    $link.Save()
    # The "Run as administrator" checkbox, which WScript.Shell does not expose: bit 0x20 in byte 21 of the shortcut.
    $bytes = [IO.File]::ReadAllBytes($path)
    $bytes[21] = $bytes[21] -bor 0x20
    [IO.File]::WriteAllBytes($path, $bytes)
}

$remove = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + (Join-Path $Target 'uninstall.ps1') + '"'
New-Item $RegKey -Force | Out-Null
$values = @{
    DisplayName = 'Taktwerk'; DisplayVersion = (Get-Item $exe).VersionInfo.FileVersion; DisplayIcon = $exe
    Publisher = 'Taktwerk'; InstallLocation = $Target; UninstallString = $remove
}
foreach ($v in $values.GetEnumerator()) { New-ItemProperty $RegKey -Name $v.Key -Value $v.Value -Force | Out-Null }
foreach ($n in 'NoModify', 'NoRepair') { New-ItemProperty $RegKey -Name $n -Value 1 -PropertyType DWord -Force | Out-Null }
New-ItemProperty $RegKey -Name EstimatedSize -Value ([int]((Get-Item $exe).Length / 1KB)) -PropertyType DWord -Force | Out-Null
Write-Host "Taktwerk is installed: $exe"
