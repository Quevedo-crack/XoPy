<#
.SYNOPSIS
  Benchmark de copia: XoPy (motor nativo y administrado), robocopy /MT:16 y Copy-Item.

.DESCRIPTION
  AUDITORÍA 3.1.3 (punto 3). Genera tres escenarios bajo -Base y copia cada uno con cada herramienta,
  midiendo el tiempo con Stopwatch y comprobando que llegan todos los archivos y bytes. Escribe un CSV.

  Escenarios:
    · unico:     un archivo de -TamanoGiB GiB.
    · pequenos:  -Pequenos archivos de 4 KiB repartidos en 500 carpetas (50.000 por defecto).
    · mixto:     -Mixtos archivos de 4 KiB, 64 KiB, 1 MiB y 8 MiB en 20 carpetas.

  Limitaciones que hay que leer antes de interpretar los números:
    · El Explorador de Windows no se puede automatizar de forma fiable: se sustituye por Copy-Item y
      el CSV lo marca así («copy-item», no «explorador»).
    · Los resultados dependen del hardware. Para SSD→SSD, HDD→HDD y SMB hay que ejecutar el script con
      -Base y -Destino en cada configuración (SMB: rutas UNC). En CI solo se mide el disco del runner.
    · Un solo resultado no es concluyente: usa -Repeticiones 3 o más en hardware real.
    · No se ha ejecutado en Windows al escribir este script: su primera ejecución es la prueba real.

.PARAMETER XoPyExe
  Ruta a XoPy.exe (versión autocontenida). Se usa con --to, --engine y --exit.
#>
param(
    [Parameter(Mandatory = $true)][string]$XoPyExe,
    [Parameter(Mandatory = $true)][string]$Base,
    [Parameter(Mandatory = $true)][string]$Destino,
    [Parameter(Mandatory = $true)][string]$Salida,
    [string]$Etiqueta = 'sin etiqueta',
    [int]$TamanoGiB = 4,
    [int]$Pequenos = 50000,
    [int]$Mixtos = 400,
    [int]$Repeticiones = 3,
    [int]$TiempoMaximoSegundos = 3600
)

$ErrorActionPreference = 'Stop'

function Nuevo-Archivo([string]$ruta, [long]$bytes) {
    New-Item -ItemType Directory -Force (Split-Path $ruta) | Out-Null
    $fs = [IO.File]::Create($ruta)
    try {
        $buffer = New-Object byte[] (1MB)
        $resto = $bytes
        while ($resto -gt 0) {
            $n = [int][Math]::Min([long]$buffer.Length, $resto)
            $fs.Write($buffer, 0, $n)
            $resto -= $n
        }
    }
    finally { $fs.Dispose() }
}

function Medir-Carpeta([string]$carpeta) {
    $archivos = @(Get-ChildItem -LiteralPath $carpeta -Recurse -File -ErrorAction SilentlyContinue)
    $bytes = ($archivos | Measure-Object Length -Sum).Sum
    if ($null -eq $bytes) { $bytes = 0 }
    return [pscustomobject]@{ Archivos = $archivos.Count; Bytes = [long]$bytes }
}

# ---------- Escenarios (se generan una vez y se reutilizan si ya existen con el tamaño correcto) ----------
$escenarios = @()

$carpetaUnico = Join-Path $Base 'unico'
$esperadoUnico = [long]$TamanoGiB * 1GB
$archivoUnico = Join-Path $carpetaUnico 'grande.bin'
if (-not ((Test-Path $archivoUnico) -and ((Get-Item $archivoUnico).Length -eq $esperadoUnico))) {
    Remove-Item $carpetaUnico -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "Generando 1 archivo de $TamanoGiB GiB..."
    Nuevo-Archivo $archivoUnico $esperadoUnico
}
$escenarios += [pscustomobject]@{ Id = 'unico'; Carpeta = $carpetaUnico }

$carpetaPequenos = Join-Path $Base 'pequenos'
$ultimoPequeno = Join-Path $carpetaPequenos ("c{0}\p{1}.bin" -f (($Pequenos - 1) % 500), ($Pequenos - 1))
if (-not (Test-Path $ultimoPequeno)) {
    Remove-Item $carpetaPequenos -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "Generando $Pequenos archivos de 4 KiB..."
    for ($i = 0; $i -lt $Pequenos; $i++) {
        Nuevo-Archivo (Join-Path $carpetaPequenos ("c{0}\p{1}.bin" -f ($i % 500), $i)) 4KB
    }
}
$escenarios += [pscustomobject]@{ Id = 'pequenos'; Carpeta = $carpetaPequenos }

$carpetaMixto = Join-Path $Base 'mixto'
$ultimoMixto = Join-Path $carpetaMixto ("m{0}\x{1}.bin" -f (($Mixtos - 1) % 20), ($Mixtos - 1))
if (-not (Test-Path $ultimoMixto)) {
    Remove-Item $carpetaMixto -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "Generando $Mixtos archivos mixtos..."
    $tamanos = @(4KB, 64KB, 1MB, 8MB)
    for ($i = 0; $i -lt $Mixtos; $i++) {
        $tamano = $tamanos[$i % 4]
        Nuevo-Archivo (Join-Path $carpetaMixto ("m{0}\x{1}.bin" -f ($i % 20), $i)) $tamano
    }
}
$escenarios += [pscustomobject]@{ Id = 'mixto'; Carpeta = $carpetaMixto }

foreach ($e in $escenarios) {
    $e | Add-Member -NotePropertyName Esperado -NotePropertyValue (Medir-Carpeta $e.Carpeta) -Force
    Write-Host ("Escenario {0}: {1} archivos, {2:N0} bytes" -f $e.Id, $e.Esperado.Archivos, $e.Esperado.Bytes)
}

# ---------- Herramientas ----------
$herramientas = @(
    [pscustomobject]@{ Id = 'xopy-nativo'; Motor = 'native' },
    [pscustomobject]@{ Id = 'xopy-administrado'; Motor = 'managed' },
    [pscustomobject]@{ Id = 'robocopy-mt16' },
    [pscustomobject]@{ Id = 'copy-item' }
)

New-Item -ItemType Directory -Force $Destino | Out-Null
$filas = New-Object System.Collections.Generic.List[object]

foreach ($e in $escenarios) {
    foreach ($h in $herramientas) {
        for ($r = 1; $r -le $Repeticiones; $r++) {
            $dst = Join-Path $Destino ("{0}-{1}-{2}" -f $e.Id, $h.Id, $r)
            Remove-Item -LiteralPath $dst -Recurse -Force -ErrorAction SilentlyContinue
            # Con una instancia de XoPy abierta, la copia se entregaría a ella y este proceso saldría antes de tiempo.
            Get-Process XoPy -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
            Start-Sleep -Seconds 2

            $falloCopia = $null
            $crono = [Diagnostics.Stopwatch]::StartNew()
            try {
                if ($h.Id -like 'xopy-*') {
                    $p = Start-Process -FilePath $XoPyExe -ArgumentList @($e.Carpeta, '--to', $dst, '--engine', $h.Motor, '--exit') -PassThru
                    if (-not $p.WaitForExit($TiempoMaximoSegundos * 1000)) {
                        $p.Kill()
                        throw "XoPy ($($h.Motor)) no terminó en $TiempoMaximoSegundos s"
                    }
                }
                elseif ($h.Id -eq 'robocopy-mt16') {
                    & robocopy.exe $e.Carpeta $dst /E /MT:16 /NFL /NDL /NJH /NJS /NP | Out-Null
                    # robocopy: códigos 0-7 son éxito (con o sin copias); 8 o más, fallo.
                    if ($LASTEXITCODE -ge 8) { throw "robocopy terminó con código $LASTEXITCODE" }
                }
                else {
                    Copy-Item -LiteralPath $e.Carpeta -Destination $dst -Recurse -Force
                }
            }
            catch {
                $falloCopia = $_.Exception.Message
            }
            $crono.Stop()

            $medido = Medir-Carpeta $dst
            $correcto = ($null -eq $falloCopia) -and ($medido.Archivos -eq $e.Esperado.Archivos) -and ($medido.Bytes -eq $e.Esperado.Bytes)
            $segundos = [math]::Round($crono.Elapsed.TotalSeconds, 2)
            $mbps = if ($segundos -gt 0) { [math]::Round(($medido.Bytes / 1MB) / $crono.Elapsed.TotalSeconds, 1) } else { 0 }
            $fila = [pscustomobject]@{
                Etiqueta = $Etiqueta; Escenario = $e.Id; Herramienta = $h.Id; Repeticion = $r
                Segundos = $segundos; MBps = $mbps; Archivos = $medido.Archivos; Bytes = $medido.Bytes
                Correcto = $correcto; Error = $falloCopia
            }
            $filas.Add($fila)
            Write-Host ("{0} {1} #{2}: {3} s, {4} MB/s, {5} archivos, correcto={6} {7}" -f $e.Id, $h.Id, $r, $segundos, $mbps, $medido.Archivos, $correcto, $falloCopia)
            Remove-Item -LiteralPath $dst -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

New-Item -ItemType Directory -Force (Split-Path $Salida) | Out-Null
$filas | Export-Csv -LiteralPath $Salida -NoTypeInformation -Encoding UTF8

# Resumen: mediana de segundos por escenario y herramienta.
$resumen = $filas | Group-Object Escenario, Herramienta | ForEach-Object {
    $ordenados = @($_.Group | Sort-Object Segundos)
    $n = $ordenados.Count
    $mediana = if ($n % 2) { $ordenados[($n - 1) / 2].Segundos } else { ($ordenados[$n / 2 - 1].Segundos + $ordenados[$n / 2].Segundos) / 2 }
    [pscustomobject]@{ Escenario = $_.Group[0].Escenario; Herramienta = $_.Group[0].Herramienta; MedianaSegundos = $mediana; Correctas = @($_.Group | Where-Object Correcto).Count; Total = $n }
}
Write-Host "`nResumen ($Etiqueta):"
$resumen | Format-Table -AutoSize | Out-String | Write-Host

$malas = @($filas | Where-Object { -not $_.Correcto })
if ($malas.Count -gt 0) {
    Write-Host "::error::$($malas.Count) ejecución(es) no copiaron todo lo esperado"
    exit 1
}
exit 0
