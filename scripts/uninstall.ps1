<#
.SYNOPSIS
    Removes Daikon for the current user. Saved reminders are kept unless -RemoveData is given.
#>
param([switch]$RemoveData)

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Daikon'
$data = Join-Path $env:LOCALAPPDATA 'Daikon'
$exe = Join-Path $target 'Daikon.exe'

function Get-Installed { Get-Process Daikon -ErrorAction SilentlyContinue | Where-Object Path -eq $exe }
if (Test-Path $exe) {
    if (Get-Installed) {
        & $exe --quit | Out-Null
        for ($i = 0; (Get-Installed) -and $i -lt 50; $i++) { Start-Sleep -Milliseconds 100 }
        if (Get-Installed) { throw 'Daikon is still running. Quit it from its tray icon, then try again.' }
    }

    # Startup entry, menus, browser registration and notifications.
    Start-Process $exe '--unregister' -Wait
    Set-Location $env:TEMP
    Remove-Item $target -Recurse -Force
}

Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'Daikon.lnk') -ErrorAction SilentlyContinue
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Daikon' -Recurse -ErrorAction SilentlyContinue
if ($RemoveData -and (Test-Path $data)) {
    Remove-Item $data -Recurse -Force
    Write-Host 'Removed Daikon and all reminders.'
}
else {
    Write-Host "Removed Daikon. Your reminders are still in $data"
}
