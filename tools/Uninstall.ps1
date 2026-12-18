# Quita el bloqueo del sistema (pide permiso de administrador), el arranque automatico,
# el acceso directo y la app. Con -BorrarConfiguracion tambien borra tus listas.
param([switch]$BorrarConfiguracion)
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\UtilLockDesktop'
$exe = Join-Path $target 'UtilLockDesktop.exe'

$running = Get-Process UtilLockDesktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if ($running) { $running | Stop-Process; $running | Wait-Process -Timeout 10 }

$changed = (Test-Path (Join-Path $env:ProgramData 'UtilLockDesktop\applied.json')) -or
    (Select-String -Path "$env:SystemRoot\System32\drivers\etc\hosts" -SimpleMatch '# >>> UtilLockDesktop' -Quiet)
if ($changed) {
    if (-not (Test-Path $exe)) { throw "Falta $exe. Ejecuta tools\Install.ps1 y vuelve a desinstalar." }
    $remove = Start-Process $exe -ArgumentList '--remove' -Verb RunAs -Wait -PassThru
    if ($remove.ExitCode -ne 0) { throw 'No se pudo quitar el bloqueo del sistema; no se ha desinstalado nada.' }
}

Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name UtilLockDesktop -ErrorAction SilentlyContinue
$link = Join-Path ([Environment]::GetFolderPath('Desktop')) 'UtilLock.lnk'
if (Test-Path $link) { Remove-Item $link }
if (Test-Path $target) { Remove-Item $target -Recurse }
if ($BorrarConfiguracion) {
    $settings = Join-Path $env:APPDATA 'UtilLockDesktop'
    if (Test-Path $settings) { Remove-Item $settings -Recurse }
}
'UtilLock desinstalado.'
