# Compila UtilLock, lo copia a %LOCALAPPDATA%\Programs y crea el acceso directo del Escritorio.
# No cambia nada del sistema: el bloqueo solo se aplica al pulsar "Activar" dentro de la app.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$target = Join-Path $env:LOCALAPPDATA 'Programs\UtilLockDesktop'
$exe = Join-Path $target 'UtilLockDesktop.exe'

$running = Get-Process UtilLockDesktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if ($running) { $running | Stop-Process; $running | Wait-Process -Timeout 10 }

dotnet publish (Join-Path $root 'src\UtilLockDesktop\UtilLockDesktop.csproj') -c Release -o $target --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'La compilacion fallo.' }

$link = Join-Path ([Environment]::GetFolderPath('Desktop')) 'UtilLock.lnk'
$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = $target
$shortcut.Description = 'UtilLock: bloqueo de sitios y palabras'
$shortcut.Save()

"Instalado en $target"
"Acceso directo: $link"
