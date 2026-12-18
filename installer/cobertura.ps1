# Junta las mediciones y escribe el porcentaje de líneas cubiertas, por archivo.
$ErrorActionPreference = 'Stop'
$parts = Get-ChildItem cobertura\*.xml | ForEach-Object FullName
if (-not $parts) { 'No hay mediciones.'; exit 0 }
dotnet-coverage merge -f cobertura -o cobertura/total.cobertura $parts | Out-Null
[xml]$report = Get-Content cobertura/total.cobertura
$lines = @{}
foreach ($class in $report.SelectNodes("//package[contains(@name,'UtilLockDesktop') and not(contains(@name,'Tests'))]//class")) {
    $file = ($class.filename -replace '.*[\\/]src[\\/]UtilLockDesktop[\\/]', '')
    if ($file -match '\.g(\.i)?\.cs$' -or $file -match '[\\/]obj[\\/]') { continue }
    foreach ($line in $class.SelectNodes('lines/line')) {
        $key = "$file|$($line.number)"
        $lines[$key] = [bool]$lines[$key] -or ([int]$line.hits -gt 0)
    }
}
$rows = $lines.Keys | Group-Object { $_.Split('|')[0] } | Sort-Object Name | ForEach-Object {
    $covered = @($_.Group | Where-Object { $lines[$_] }).Count
    [pscustomobject]@{ Archivo = $_.Name; Cubiertas = $covered; Total = $_.Count; Porcentaje = [math]::Round(100 * $covered / $_.Count) }
}
$all = ($rows | Measure-Object Total -Sum).Sum
$done = ($rows | Measure-Object Cubiertas -Sum).Sum
$rows | Format-Table -AutoSize | Out-String -Width 160
"COBERTURA TOTAL: $done de $all lineas ($([math]::Round(100 * $done / [math]::Max(1, $all))) %)"
if ($env:GITHUB_STEP_SUMMARY) {
    @("### Cobertura: $([math]::Round(100 * $done / [math]::Max(1, $all))) %", '', '| Archivo | % | Líneas |', '|---|---|---|') +
        ($rows | ForEach-Object { "| $($_.Archivo) | $($_.Porcentaje) | $($_.Cubiertas)/$($_.Total) |" }) |
        Add-Content $env:GITHUB_STEP_SUMMARY -Encoding utf8
}
