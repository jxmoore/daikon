<#
.SYNOPSIS
    Builds Daikon and installs it for the current user. No administrator rights needed.
.PARAMETER SelfContained
    Include the .NET runtime, so that it does not have to be installed separately (about 150 MB more).
#>
param([switch]$SelfContained)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$staging = Join-Path $root 'artifacts\publish'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Daikon'
$exe = Join-Path $target 'Daikon.exe'

if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
dotnet publish (Join-Path $root 'src\Daikon') -c Release -r win-x64 -p:PublishReadyToRun=true "--self-contained=$([bool]$SelfContained)" -o $staging --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

# Only the installed copy: a development build may be running from another folder.
function Get-Installed { Get-Process Daikon -ErrorAction SilentlyContinue | Where-Object Path -eq $exe }
if (Get-Installed) {
    & $exe --quit | Out-Null
    for ($i = 0; (Get-Installed) -and $i -lt 50; $i++) { Start-Sleep -Milliseconds 100 }
    if (Get-Installed) { throw 'Daikon is still running. Quit it from its tray icon, then try again.' }
}

if (Test-Path $exe) { Remove-Item $target -Recurse -Force }
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item "$staging\*" $target -Recurse
Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') $target

$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'Daikon.lnk'))
$shortcut.TargetPath = $exe
$shortcut.Description = 'Reminders for text, pictures and files'
$shortcut.Save()

# Lists Daikon under Settings > Apps > Installed apps.
$entry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Daikon'
New-Item $entry -Force | Out-Null
Set-ItemProperty $entry DisplayName 'Daikon'
Set-ItemProperty $entry DisplayIcon $exe
Set-ItemProperty $entry DisplayVersion (Get-Item $exe).VersionInfo.FileVersion
Set-ItemProperty $entry Publisher 'Daikon'
Set-ItemProperty $entry InstallLocation $target
Set-ItemProperty $entry UninstallString "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$target\uninstall.ps1`""
Set-ItemProperty $entry NoModify 1 -Type DWord
Set-ItemProperty $entry NoRepair 1 -Type DWord

Start-Process $exe
Write-Host "Installed Daikon to $target"
