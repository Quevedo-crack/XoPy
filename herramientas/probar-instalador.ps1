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

# AUDITORÍA 3.1.3 (punto 2): en una instalación SILENCIOSA no se ejecuta NextButtonClick. La validación de la
# carpeta corre en PrepareToInstall, que sí se ejecuta en silencio: debe abortar con una carpeta que usuarios sin
# privilegios pueden modificar, y no dejar nada dentro.
function Probar-CarpetaInsegura {
    Write-Host '== Caso C (/DIR en carpeta escribible por usuarios; debe abortar)'
    $inseguro = Join-Path $env:SystemDrive 'XoPy-prueba-escribible'
    if (Test-Path $inseguro) { Remove-Item $inseguro -Recurse -Force -ErrorAction SilentlyContinue }
    New-Item -ItemType Directory -Path $inseguro -Force | Out-Null
    # Usuarios (S-1-5-32-545) con permiso de Modificar: CarpetaSegura debe rechazarla.
    & icacls.exe $inseguro /grant '*S-1-5-32-545:(OI)(CI)M' | Out-Null
    try {
        # Con límite de tiempo: en la primera ejecución el instalador NO terminó con una carpeta insegura (se quedó
        # esperando). Se registra el estado para diagnosticarlo: registro de Inno, ventana principal y archivos creados.
        $registro = Join-Path $env:TEMP 'xopy-caso-c-inno.log'
        $argumentos = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', "/DIR=$inseguro", "/LOG=$registro")
        $p = Start-Process -FilePath $Instalador -ArgumentList $argumentos -PassThru
        $termino = $p.WaitForExit(300000)
        if (-not $termino) {
            $titulo = $p.MainWindowTitle
            Write-Host "::error::Caso C: el instalador sigue en marcha 5 min después de rechazar la carpeta (ventana: '$titulo')"
            $p.Kill()
            $p.WaitForExit()
        }
        # Las líneas van como anotaciones (::notice) para que se vean en CI sin abrir el registro completo.
        # Una sola anotación compacta: las anotaciones de CI se truncan y no se pueden descargar artefactos desde fuera.
        $cola = if (Test-Path $registro) { (Get-Content $registro -Tail 12 | ForEach-Object { $_.Trim() }) -join ' | ' } else { 'sin registro de Inno' }
        if ($cola.Length -gt 1200) { $cola = $cola.Substring($cola.Length - 1200) }
        Write-Host "::notice title=Caso C diagnostico::termino=$termino; codigo=$(if ($termino) { $p.ExitCode } else { 'colgado' }); archivos=$((Get-ChildItem $inseguro -Force -ErrorAction SilentlyContinue | Measure-Object).Count); registro: $cola"

        Comprobar $termino 'el instalador termina solo (sin quedarse esperando) con una carpeta escribible por usuarios'
        if ($termino) { Comprobar ($p.ExitCode -ne 0) "el instalador aborta en silencio con una carpeta escribible por usuarios (código $($p.ExitCode))" }
        Comprobar (-not (Test-Path (Join-Path $inseguro 'XoPy.exe'))) 'no se copia XoPy.exe en la carpeta insegura'
        Comprobar (-not (Test-Path (Join-Path $inseguro 'unins000.exe'))) 'no queda desinstalador en la carpeta insegura'
    }
    finally {
        Remove-Item $inseguro -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Probar-CarpetaInsegura

if ($fallos.Count -gt 0) {
    Write-Host "`n$($fallos.Count) comprobación(es) fallida(s)."
    exit 1
}
Write-Host "`nTodas las comprobaciones del instalador superadas."
exit 0
