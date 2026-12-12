$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'dist\ZinniaPen.exe'
$target = Join-Path $env:LOCALAPPDATA 'Programs\ZinniaPen'
$exe = Join-Path $target 'ZinniaPen.exe'

# Ask a running copy to close before replacing it.
if (Get-Process ZinniaPen -ErrorAction SilentlyContinue) {
    & $exe --quit
    Get-Process ZinniaPen -ErrorAction SilentlyContinue | Wait-Process -Timeout 10
}

New-Item -ItemType Directory -Force $target, (Join-Path $target 'fonte\src') | Out-Null
Copy-Item $source $exe -Force
Copy-Item (Join-Path $PSScriptRoot 'src\*') (Join-Path $target 'fonte\src') -Force
Copy-Item (Join-Path $PSScriptRoot '*.ps1'), (Join-Path $PSScriptRoot 'app.manifest') (Join-Path $target 'fonte') -Force

$link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'Zinnia Pen.lnk'))
$link.TargetPath = $exe
$link.WorkingDirectory = $target
$link.Description = 'Driver da mesa digitalizadora Zinnia'
$link.Save()

Start-Process $exe
Start-Sleep -Seconds 4
"instalado em $target"
"processo: $((Get-Process ZinniaPen -ErrorAction SilentlyContinue).Id)"
"inicializacao: $((Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run').ZinniaPen)"
Get-Content (Join-Path $env:APPDATA 'ZinniaPen\log.txt') -Tail 5 -ErrorAction SilentlyContinue
