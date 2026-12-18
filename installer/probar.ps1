# Instala, arranca, aplica el bloqueo y desinstala en una máquina desechable de GitHub Actions.
# NO ejecutar en un equipo de verdad: cambia hosts y políticas de navegador.
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'Esta prueba es solo para GitHub Actions.' }
function Assert($condition, $what) { if (-not $condition) { throw "FALLA: $what" }; "ok    $what" }

$setup = (Get-ChildItem dist\UtilLock-Setup-*.exe).FullName
$app = Join-Path $env:LOCALAPPDATA 'Programs\UtilLockDesktop'
$exe = Join-Path $app 'UtilLockDesktop.exe'
$hosts = "$env:SystemRoot\System32\drivers\etc\hosts"
$link = Join-Path ([Environment]::GetFolderPath('Desktop')) 'UtilLock.lnk'

$install = Start-Process $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=desktopicon' -Wait -PassThru
Assert ($install.ExitCode -eq 0) 'el instalador termina bien'
Assert (Test-Path $exe) 'la app queda instalada'
Assert (Test-Path (Join-Path $app 'coreclr.dll')) 'trae .NET incluido'
Assert (Test-Path $link) 'crea el acceso directo del Escritorio'

$running = Start-Process $exe -PassThru
Start-Sleep 10
Assert (-not $running.HasExited) 'la app arranca y sigue abierta'
Stop-Process -Id $running.Id
$running.WaitForExit()

$config = Join-Path $env:RUNNER_TEMP 'config.json'
'{"Enabled":true,"Keywords":["pruebaci"],"Domains":["example.org"],"BlockAdultList":true,"FamilyDns":false}' | Set-Content $config -Encoding utf8
# Una política que ya existía tiene que sobrevivir a instalar, bloquear y desinstalar.
$chrome = 'HKLM:\SOFTWARE\Policies\Google\Chrome\URLBlocklist'
New-Item $chrome -Force | Out-Null
Set-ItemProperty $chrome -Name '1' -Value 'previo.invalid'
function Blocklist($path) { $key = Get-Item $path -ErrorAction SilentlyContinue; if ($key) { $key.GetValueNames() | ForEach-Object { $key.GetValue($_) } } }

$apply = Start-Process $exe -ArgumentList '--apply', "`"$config`"" -Wait -PassThru
Assert ($apply.ExitCode -eq 0) 'aplica el bloqueo'
Assert (Select-String -Path $hosts -SimpleMatch 'example.org' -Quiet) 'hosts queda bloqueado'
Assert ((Blocklist $chrome) -contains 'example.org') 'Chrome recibe la política'
Assert ((Blocklist $chrome) -contains 'previo.invalid') 'no pisa la política que ya había'
Assert ((Blocklist 'HKLM:\SOFTWARE\Policies\Microsoft\Edge\URLBlocklist') -contains 'example.org') 'Edge recibe la política'

Start-Process (Join-Path $app 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
for ($i = 0; $i -lt 60 -and (Test-Path $exe); $i++) { Start-Sleep 1 }
Assert (-not (Test-Path $exe)) 'se desinstala'
Assert (-not (Select-String -Path $hosts -SimpleMatch 'example.org' -Quiet)) 'al desinstalar hosts queda limpio'
Assert (-not (Test-Path "$env:ProgramData\UtilLockDesktop\applied.json")) 'no queda bloqueo aplicado'
Assert ((Blocklist $chrome) -notcontains 'example.org') 'quita su política de Chrome'
Assert ((Blocklist $chrome) -contains 'previo.invalid') 'conserva la política que ya había'
Assert (-not (Test-Path $link)) 'quita el acceso directo'
