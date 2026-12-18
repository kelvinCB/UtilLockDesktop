# Recorre la ventana con acciones simuladas y prueba la vigilancia con un Edge de verdad.
# Pensado para la máquina desechable de GitHub Actions (abre un navegador).
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'Esta prueba es solo para GitHub Actions.' }
$exe = (Resolve-Path publish\UtilLockDesktop.exe).Path
New-Item -ItemType Directory -Force pantallas, cobertura | Out-Null
$screens = (Resolve-Path pantallas).Path

function Invoke-Covered($name, $arguments) {
    dotnet-coverage collect -f cobertura -o "cobertura/$name.xml" "`"$exe`" $arguments" | Out-Host
    return $LASTEXITCODE
}

$code = Invoke-Covered 'ventana' "--ui-preview `"$screens`""
if (Test-Path "$screens\error.txt") { Get-Content "$screens\error.txt" }
Get-Content "$screens\resultado.txt"
if ($code -ne 0 -or (Select-String -Path "$screens\resultado.txt" -SimpleMatch 'FALLA' -Quiet)) { throw 'La prueba de la ventana falló.' }

# Vigilante real: un Edge aparte abre una búsqueda prohibida y hay que verlo bloqueado.
$config = Join-Path $env:RUNNER_TEMP 'watch.json'
'{"Enabled":true,"Keywords":["pruebaci"],"Domains":[],"BlockAdultList":false,"FamilyDns":false}' | Set-Content $config -Encoding utf8
$result = Join-Path $screens 'vigilancia.txt'
$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
$browser = Start-Job -ArgumentList $edge, (Join-Path $env:RUNNER_TEMP 'perfil-edge') -ScriptBlock {
    param($edge, $profile)
    Start-Sleep 12
    Start-Process $edge -ArgumentList "--user-data-dir=`"$profile`"", '--no-first-run', '--no-default-browser-check', 'https://example.com/?q=pruebaci'
}
$code = Invoke-Covered 'vigilancia' "--ui-watch-test `"$config`" 45 `"$result`""
Receive-Job $browser -Wait | Out-Host
$text = Get-Content $result -Raw
"vigilancia: $text"
Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
if ($code -ne 0 -or $text -notmatch 'bloqueos=[1-9]') { throw 'El vigilante no bloqueó el navegador.' }
