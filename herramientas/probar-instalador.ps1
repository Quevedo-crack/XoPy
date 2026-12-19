<#
.SYNOPSIS
  Prueba REAL del instalador en Windows: instala en silencio con y sin «Iniciar con Windows» y comprueba
  la tarea programada, el ajuste de XoPy y el registro. Después desinstala.

.DESCRIPTION
  Caso A («Iniciar con Windows» marcado):
    - la tarea XoPyInicio existe con disparador AL INICIAR SESIÓN (LogonTrigger);
    - settings.json tiene StartWithWindows = true;
    - no hay ninguna entrada Run antigua «XoPy».
  Caso B (desmarcado):
    - la tarea XoPyInicio existe pero SIN LogonTrigger (solo un disparador de fecha lejana, 2099);
    - settings.json tiene StartWithWindows = false.
  Cada caso termina desinstalando, y se comprueba que la tarea desaparece.

  Sale con código 0 si todo se cumple; 1 si algo falla (cada fallo se escribe como «FALLO ...»).

.PARAMETER Instalador
  Ruta al XoPy-Setup-win-x64.exe compilado.
#>
param(
    [Parameter(Mandatory = $true)][string]$Instalador,
    [string]$Carpeta = (Join-Path $env:ProgramFiles 'XoPy')
)

$ErrorActionPreference = 'Stop'
trap { Write-Host "::error::Excepción en la prueba de casillas (línea $($_.InvocationInfo.ScriptLineNumber)): $($_.Exception.Message)"; exit 1 }
$fallos = New-Object System.Collections.Generic.List[string]
$ajustes = Join-Path $env:LOCALAPPDATA 'XoPy\settings.json'
$desinstalador = Join-Path $Carpeta 'unins000.exe'

function Comprobar([bool]$condicion, [string]$mensaje) {
    if ($condicion) { Write-Host "  ok   $mensaje" } else { Write-Host "  FALLO $mensaje"; Write-Host "::error::Casillas: $mensaje"; $fallos.Add($mensaje) }
}

function Instalar([string]$tareas) {
    if (Test-Path $ajustes) { Remove-Item $ajustes -Force }
    $argumentos = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', "/TASKS=$tareas")
    $p = Start-Process -FilePath $Instalador -ArgumentList $argumentos -PassThru -Wait
    return $p.ExitCode
}

function Tarea-Xml {
    $salida = & schtasks.exe /Query /TN XoPyInicio /XML 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    return ($salida -join "`n")
}

function Ajustes-Arranque {
    if (-not (Test-Path $ajustes)) { return $null }
    # settings.json se escribe con PascalCase (JsonSerializer por defecto): se busca sin distinguir mayúsculas.
    $json = Get-Content $ajustes -Raw | ConvertFrom-Json
    return [bool]$json.StartWithWindows
}

function Ejecutar-Caso([string]$nombre, [string]$tareas, [bool]$esperaArranque) {
    Write-Host "== Caso $nombre (TASKS=$tareas)"
    $codigo = Instalar $tareas
    Comprobar ($codigo -eq 0) "el instalador termina con código 0 (es $codigo)"
    Comprobar (Test-Path (Join-Path $Carpeta 'XoPy.exe')) 'XoPy.exe instalado en la carpeta de instalación'

    $xml = Tarea-Xml
    Comprobar ($null -ne $xml) 'existe la tarea programada XoPyInicio'
    if ($null -ne $xml) {
        $tieneLogon = $xml -match '<LogonTrigger>'
        $tieneFechaLejana = $xml -match '2099-01-01'
        if ($esperaArranque) {
            Comprobar $tieneLogon 'la tarea arranca AL INICIAR SESIÓN (LogonTrigger)'
        } else {
            Comprobar (-not $tieneLogon) 'la tarea NO arranca al iniciar sesión (sin LogonTrigger)'
            Comprobar $tieneFechaLejana 'la tarea conserva solo el disparador de fecha lejana (2099)'
        }
    }

    $arranque = Ajustes-Arranque
    Comprobar ($arranque -eq $esperaArranque) "settings.json: StartWithWindows = $esperaArranque (es '$arranque')"

    $run = Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name XoPy -ErrorAction SilentlyContinue
    Comprobar ($null -eq $run) 'no queda ninguna entrada Run antigua «XoPy»'

    if (Test-Path $desinstalador) {
        $u = Start-Process -FilePath $desinstalador -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
        Comprobar ($u.ExitCode -eq 0) "la desinstalación termina con código 0 (es $($u.ExitCode))"
    } else {
        Comprobar $false "existe el desinstalador ($desinstalador)"
    }
    Comprobar ($null -eq (Tarea-Xml)) 'la desinstalación elimina la tarea XoPyInicio'
}

# Estado limpio: si queda una instalación previa (otra prueba del mismo trabajo), se desinstala primero.
Get-Process XoPy -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
if (Test-Path $desinstalador) {
    Start-Process -FilePath $desinstalador -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait | Out-Null
}
Remove-Item -LiteralPath $ajustes -Force -ErrorAction SilentlyContinue

Ejecutar-Caso 'A (arranque marcado)' 'autostart,replacecopier' $true
Ejecutar-Caso 'B (arranque desmarcado)' 'replacecopier' $false

if ($fallos.Count -gt 0) {
    Write-Host "`n$($fallos.Count) comprobación(es) fallida(s)."
    exit 1
}
Write-Host "`nTodas las comprobaciones del instalador superadas."
exit 0
