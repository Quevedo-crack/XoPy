<#
  Pruebas automatizadas de installer/comprobar-carpeta.ps1 con ACL REALES en Windows.
  Crea carpetas con permisos conocidos bajo C:\XoPyPruebaPermisos y comprueba el código de salida:
    0 = segura, 1 = no segura, 2 = no se pudo comprobar.
  Debe ejecutarse elevado (el instalador también lo está).
#>
param(
    [string]$Script = (Join-Path $PSScriptRoot '..\installer\comprobar-carpeta.ps1')
)

$ErrorActionPreference = 'Stop'
# Cualquier excepción no controlada se anota (visible en GitHub sin descargar el log del paso).
trap { Write-Host "::error::Excepción en la prueba de permisos (línea $($_.InvocationInfo.ScriptLineNumber)): $($_.Exception.Message)"; exit 1 }
$raiz = 'C:\XoPyPruebaPermisos'
$fallos = New-Object System.Collections.Generic.List[string]
$pasadas = 0

function Icacls([string[]]$argumentos) {
    $salida = & icacls.exe @argumentos 2>&1
    if ($LASTEXITCODE -ne 0) { throw "icacls falló: $($argumentos -join ' ') -> $salida" }
}

# Carpeta con ACL solo para administración (SYSTEM y Administradores) y lectura para usuarios.
function Carpeta-Segura([string]$ruta) {
    New-Item -ItemType Directory -Force -Path $ruta | Out-Null
    Icacls @($ruta, '/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', '*S-1-5-32-545:(OI)(CI)RX')
}

# Carpeta que un usuario sin privilegios puede modificar (Usuarios con Modificar).
function Carpeta-Debil([string]$ruta) {
    New-Item -ItemType Directory -Force -Path $ruta | Out-Null
    Icacls @($ruta, '/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', '*S-1-5-32-545:(OI)(CI)M')
}

function Comprobar([string]$nombre, [string]$ruta, [int]$esperado) {
    $salida = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $Script -Ruta $ruta 2>&1
    $codigo = $LASTEXITCODE
    if ($codigo -eq $esperado) {
        $script:pasadas++
        Write-Host "  ok    $nombre (salida $codigo)"
    } else {
        $fallos.Add("${nombre}: se esperaba $esperado y salió $codigo. Salida: $($salida -join ' | ')")
        Write-Host "  FALLO $nombre (salida $codigo, se esperaba $esperado)"
        Write-Host "::error::Permisos - ${nombre}: se esperaba $esperado y salió $codigo. $($salida -join ' | ')"
    }
}

if (Test-Path $raiz) { & icacls.exe $raiz /reset /T /C /Q | Out-Null; Remove-Item -Recurse -Force $raiz }
New-Item -ItemType Directory -Force -Path $raiz | Out-Null
# La raíz de la prueba también es una carpeta superior: se fija como segura para aislar cada caso.
Carpeta-Segura $raiz

Write-Host '== Carpetas seguras y no seguras'

# 1. Destino seguro, superiores seguras: debe admitirse.
$a = Join-Path $raiz 'seguro\app'
Carpeta-Segura (Join-Path $raiz 'seguro')
Carpeta-Segura $a
Comprobar 'destino y superiores seguros' $a 0

# 1b. Regresión: ACEs de «Paquetes de aplicación» de solo LECTURA (como en C:\Program Files) no impiden instalar.
$paquetes = Join-Path $raiz 'paquetes'
Carpeta-Segura $paquetes
Icacls @($paquetes, '/grant', '*S-1-15-2-1:(OI)(CI)RX', '/grant', '*S-1-15-2-2:(OI)(CI)RX')
Comprobar 'paquetes de aplicación de solo lectura en la superior' (Join-Path $paquetes 'app') 0

# 2. Destino seguro dentro de una carpeta superior que los usuarios pueden modificar: NO segura.
Carpeta-Debil (Join-Path $raiz 'debil')
$b = Join-Path $raiz 'debil\app'
Carpeta-Segura $b
Comprobar 'superior modificable por usuarios' $b 1

# 3. Destino que los usuarios pueden modificar: NO segura.
$c = Join-Path $raiz 'seguro\destino-debil'
Carpeta-Debil $c
Comprobar 'destino modificable por usuarios' $c 1

# 4. Archivo existente con escritura para usuarios dentro de un destino seguro: NO segura.
$d = Join-Path $raiz 'seguro\con-dll'
Carpeta-Segura $d
$dll = Join-Path $d 'XoPyShell.dll'
Set-Content -LiteralPath $dll -Value 'x'
Icacls @($dll, '/grant', '*S-1-5-32-545:(M)')
Comprobar 'archivo dentro del destino modificable por usuarios' $d 1

# 2b. Superior que solo permite CREAR archivos y carpetas (como C:\ por defecto): NO es peligrosa. Debe admitirse.
$soloCrear = Join-Path $raiz 'crear'
New-Item -ItemType Directory -Force -Path $soloCrear | Out-Null
Carpeta-Segura $soloCrear
# /grant (sin :r) AÑADE permisos sin sustituir los anteriores del mismo SID.
Icacls @($soloCrear, '/grant', '*S-1-5-32-545:(CI)(AD)', '/grant', '*S-1-5-32-545:(CI)(WD)')
$soloCrearApp = Join-Path $soloCrear 'app'
Carpeta-Segura $soloCrearApp
Comprobar 'superior que solo permite crear (como C:\\)' $soloCrearApp 0

# 5. Destino que todavía NO existe, dentro de una carpeta segura: segura (el instalador la creará restringida).
Comprobar 'destino inexistente en carpeta segura' (Join-Path $raiz 'seguro\nueva') 0

# 6. Destino que no existe, pero su carpeta superior permite a los usuarios borrar: NO segura.
Comprobar 'destino inexistente en carpeta modificable' (Join-Path $raiz 'debil\nueva') 1

# 7. Unión (punto de reanálisis) dentro de la ruta: NO segura.
$e = Join-Path $raiz 'seguro\union'
New-Item -ItemType Directory -Force -Path (Join-Path $raiz 'seguro') | Out-Null
& cmd.exe /c mklink /J "$e" (Join-Path $raiz 'debil') | Out-Null
Comprobar 'unión dentro de la ruta' (Join-Path $e 'app') 1

# 8. Ruta de un archivo que no es carpeta ni se puede comprobar: error de comprobación (2) o no segura.
$f = Join-Path $raiz 'seguro\solo-archivo.txt'
Set-Content -LiteralPath $f -Value 'x'
$salidaF = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $Script -Ruta $f 2>&1
if ($LASTEXITCODE -eq 0) { $fallos.Add("archivo como destino: debería no ser admisible y salió 0") }
else { $pasadas++; Write-Host "  ok    archivo como destino no admitido (salida $LASTEXITCODE)" }

# 9. Propietario sin privilegios sobre una carpeta de ACL seguros: NO segura (puede cambiar los permisos).
$g = Join-Path $raiz 'seguro\propietario'
Carpeta-Segura $g
$propietarioAplicado = $true
try { & icacls.exe $g /setowner '*S-1-5-32-545' | Out-Null; if ($LASTEXITCODE -ne 0) { $propietarioAplicado = $false } } catch { $propietarioAplicado = $false }
if ($propietarioAplicado) {
    Comprobar 'propietario sin privilegios' $g 1
} else {
    $fallos.Add('propietario sin privilegios: no se pudo asignar el propietario de prueba (la prueba no se ha ejecutado)')
    Write-Host '  FALLO propietario sin privilegios: no se pudo asignar el propietario (prueba no ejecutada)'
}

# Limpieza: se restablecen los permisos antes de borrar.
& icacls.exe $raiz /reset /T /C /Q | Out-Null
Remove-Item -Recurse -Force $raiz -ErrorAction SilentlyContinue

Write-Host "`n$pasadas comprobaciones superadas, $($fallos.Count) fallidas."
if ($fallos.Count -gt 0) {
    $fallos | ForEach-Object { Write-Host "FALLO: $_"; Write-Host "::error::$_" }
    exit 1
}
exit 0
