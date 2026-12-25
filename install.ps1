# Builds DarkToggle.exe, puts it in %LOCALAPPDATA%\DarkToggle, creates a Start menu
# entry and starts the app. Run it again to update.
# With -BuildOnly <folder> it only builds the .exe into that folder.
param([string]$BuildOnly)

$ErrorActionPreference = 'Stop'

$target = if ($BuildOnly) { $BuildOnly } else { Join-Path $env:LOCALAPPDATA 'DarkToggle' }
$exe = Join-Path $target 'DarkToggle.exe'
New-Item -ItemType Directory -Force $target | Out-Null

# Stop the running version, otherwise the file can't be overwritten.
Get-Process DarkToggle -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | ForEach-Object {
    Stop-Process -Id $_.Id -Force
    $_.WaitForExit()
}

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe /optimize /codepage:65001 /reference:System.Device.dll "/out:$exe" (Join-Path $PSScriptRoot 'DarkToggle.cs')
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

if ($BuildOnly) { return }

$startMenu = [Environment]::GetFolderPath('Programs')
$link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $startMenu 'Dark Toggle.lnk'))
$link.TargetPath = $exe
$link.Save()

Start-Process $exe
Write-Host "Done. Dark Toggle is running in the notification area ($exe)."
