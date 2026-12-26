# Removes Taktwerk. The backed-up old values (journal.json) are always kept.
param(
    [string]$Target    = $PSScriptRoot,
    [string]$Desktop   = [Environment]::GetFolderPath('Desktop'),
    [string]$StartMenu = [Environment]::GetFolderPath('Programs'),
    [string]$RegKey    = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Taktwerk',
    [string]$Journal   = (Join-Path $env:LOCALAPPDATA 'Taktwerk\journal.json'),
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
function Show-Box($text, $buttons) { [Windows.Forms.MessageBox]::Show($text, 'Taktwerk', $buttons, 'Information') }

$active = 0
if (Test-Path $Journal) { try { $active = @(Get-Content $Journal -Raw -Encoding UTF8 | ConvertFrom-Json | ForEach-Object { $_ }).Count } catch { $active = 1 } }
if (-not $Quiet) {
    $text = 'Remove Taktwerk from this PC?'
    if ($active -gt 0) { $text = "Some changes made by Taktwerk are still active ($active). They stay in place after removal.`n`nIf you want to undo them, click No and use `"Undo everything`" under Journal in the app.`n`nRemove anyway?" }
    if ((Show-Box $text 'YesNo') -ne 'Yes') { exit 0 }
}
$exe = Join-Path $Target 'Taktwerk.exe'
try { if (Test-Path $exe) { Remove-Item $exe -Force } }
catch {
    if (-not $Quiet) { [void](Show-Box 'Taktwerk is still open. Please close it and remove again.' 'OK') }
    exit 1
}
foreach ($folder in $Desktop, $StartMenu) {
    $link = Join-Path $folder 'Taktwerk.lnk'
    if (Test-Path $link) { Remove-Item $link -Force }
}
if (Test-Path $RegKey) { Remove-Item $RegKey -Recurse -Force }
$self = Join-Path $Target 'uninstall.ps1'
if (Test-Path $self) { Remove-Item $self -Force }
if ((Test-Path $Target) -and -not (Get-ChildItem $Target -Force)) { Remove-Item $Target -Force }
if (-not $Quiet) { [void](Show-Box 'Taktwerk has been removed.' 'OK') }
