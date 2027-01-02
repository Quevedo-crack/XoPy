<#
  Comprueba que una carpeta de instalación de XoPy NO pueda ser modificada por un usuario sin privilegios.

  XoPy se ejecuta con privilegios de administrador desde una tarea programada: si un usuario normal pudiera
  escribir en la carpeta (o en una de sus carpetas superiores), podría sustituir XoPy.exe o cargar una DLL
  y ejecutar código con privilegios elevados. Por eso NO basta con bloquear nombres de carpetas conocidos: se
  revisan las ACL reales, con SIDs (no con nombres, que cambian según el idioma de Windows).

  Qué se comprueba:
    1. La carpeta y cada carpeta superior hasta la raíz del volumen.
    2. El PROPIETARIO de cada una (quien es dueño puede cambiar los permisos).
    3. Ningún punto de reanálisis (unión, enlace simbólico) en la ruta ni dentro (desvían la escritura).
    4. Si la carpeta ya existe: cada archivo y subcarpeta dentro, con las mismas reglas.
    5. Permisos peligrosos concedidos a principales NO confiables (todos los usuarios sin privilegios):
       escribir/crear archivos, eliminar, cambiar permisos o tomar posesión, sustituir.

  Si la carpeta NO existe, se revisa la carpeta superior existente (el instalador la creará con un ACL
  restringido, y después se vuelve a comprobar).

  Salida: código 0 = segura; 1 = no segura (motivos en la salida); 2 = no se pudo comprobar.
#>
param(
    [Parameter(Mandatory = $true)][string]$Ruta,
    # Archivo UTF-8 donde se escribe el detalle (el instalador lo muestra al usuario sin problemas de codificación).
    [string]$Informe = ''
)

$ErrorActionPreference = 'Stop'
# Predicados de ACL (probados por XoPy.Tests/RondaRevision313Acl.cs). Va en la misma carpeta temporal.
. (Join-Path $PSScriptRoot 'reglas-acl.ps1')
$motivos = New-Object System.Collections.Generic.List[string]
$lineas = New-Object System.Collections.Generic.List[string]

function Salir([int]$codigo) {
    if ($Informe) {
        try { Set-Content -LiteralPath $Informe -Value $lineas -Encoding UTF8 } catch { }
    }
    exit $codigo
}

# Principales de confianza: SYSTEM, Administradores, TrustedInstaller, grupos de administración de dominio
# (-512, -519), el propio creador (CREATOR OWNER) y el usuario que instala (administrador).
$confiables = @{}
foreach ($s in @('S-1-5-18', 'S-1-5-32-544', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464', 'S-1-3-0')) {
    $confiables[$s] = $true
}
$confiables[[System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value] = $true

# Derechos peligrosos por tipo de objeto. OJO: en una CARPETA SUPERIOR «crear archivos/carpetas» (AD/WD) NO es
# peligroso por sí solo (C:\ lo concede a Usuarios por defecto y bloquearía cualquier instalación). Lo peligroso
# es poder BORRAR o RENOMBRAR el hijo (FILE_DELETE_CHILD), borrar el propio objeto, o cambiar su DACL o propietario.
$FILE_WRITE_DATA = 0x2; $FILE_APPEND_DATA = 0x4; $WRITE_EA = 0x10; $WRITE_ATTRIBUTES = 0x100
$DELETE_SUBDIR = 0x40; $DELETE = 0x10000; $WRITE_DAC = 0x40000; $WRITE_OWNER = 0x80000
$GENERIC_ALL = 0x10000000
# 3.2.6: GENERIC_WRITE también cuenta como escritura (antes faltaba en las máscaras).
$GENERIC_WRITE = 0x40000000
# Superior: borrar/renombrar hijos, borrarla, cambiar permisos o propietario.
$mascaraAncestro = $DELETE_SUBDIR -bor $DELETE -bor $WRITE_DAC -bor $WRITE_OWNER -bor $GENERIC_ALL
# Carpeta de instalación: además, poder crear archivos (DLL plantadas) o subcarpetas dentro.
$mascaraCarpeta = $mascaraAncestro -bor $FILE_WRITE_DATA -bor $FILE_APPEND_DATA -bor $GENERIC_WRITE
# Archivo: escribir su contenido, anexar, borrarlo, cambiar permisos o propietario.
$mascaraArchivo = $FILE_WRITE_DATA -bor $FILE_APPEND_DATA -bor $WRITE_EA -bor $WRITE_ATTRIBUTES -bor $DELETE -bor $WRITE_DAC -bor $WRITE_OWNER -bor $GENERIC_ALL -bor $GENERIC_WRITE

function Resolver-Sid($identidad) {
    try {
        if ($identidad -is [System.Security.Principal.SecurityIdentifier]) { return $identidad.Value }
        # Get-Acl devuelve el propietario como CADENA («BUILTIN\Administrators»): hay que convertirla con NTAccount.
        if ($identidad -is [string]) {
            return (New-Object System.Security.Principal.NTAccount($identidad)).Translate([System.Security.Principal.SecurityIdentifier]).Value
        }
        return $identidad.Translate([System.Security.Principal.SecurityIdentifier]).Value
    } catch { return $null }
}

function Es-Confiable([string]$sid) {
    if ($null -eq $sid) { return $false }
    if ($confiables.ContainsKey($sid)) { return $true }
    if ($sid -match '^S-1-5-21-.*-(512|519)$') { return $true }
    return $false
}

function Revisar-Objeto([string]$objeto, [int]$mascara, [string]$etiqueta, [bool]$ignorarSoloHerencia) {
    $item = Get-Item -LiteralPath $objeto -Force
    if ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
        $motivos.Add("$etiqueta es un punto de reanálisis (unión o enlace), no se admite: $objeto")
    }
    # API de .NET y no Get-Acl: Get-Acl depende de la autocarga del módulo Microsoft.PowerShell.Security, que
    # falla cuando PSModulePath no incluye Windows PowerShell (p. ej. heredado de pwsh). Así no depende del entorno.
    $acl = if (Test-Path -LiteralPath $objeto -PathType Container) {
        [System.IO.Directory]::GetAccessControl($objeto)
    } else {
        [System.IO.File]::GetAccessControl($objeto)
    }
    $propietario = Resolver-Sid $acl.Owner
    if (-not (Es-Confiable $propietario)) {
        $motivos.Add("$etiqueta tiene un propietario sin privilegios de administración: $objeto ($($acl.Owner))")
    }
    foreach ($ace in $acl.Access) {
        if ($ace.AccessControlType -ne [System.Security.AccessControl.AccessControlType]::Allow) { continue }
        # Una regla «solo herencia» no se aplica al propio objeto (sí a sus hijos, que también se revisan).
        # AUDITORÍA 3.1.3 (P1 2): antes era «-band 0x8», una máscara sin sentido: InheritOnly vale 2.
        if ($ignorarSoloHerencia -and -not (Regla-AplicaAlObjeto $ace.PropagationFlags)) { continue }
        $sid = Resolver-Sid $ace.IdentityReference
        if (Es-Confiable $sid) { continue }
        # Un principal solo importa si tiene derechos PELIGROSOS. Que no se pueda traducir a SID (p. ej. «ALL
        # APPLICATION PACKAGES», que solo lee y ejecuta) no es motivo por sí mismo: se decide por sus derechos.
        $derechos = [int]$ace.FileSystemRights
        $peligrosos = $derechos -band $mascara
        if ($peligrosos -eq 0) { continue }
        $nombre = "$($ace.IdentityReference)"
        if ($null -eq $sid) {
            $motivos.Add("${etiqueta}: '$nombre' (no identificado) puede escribir, eliminar o cambiar permisos en $objeto (derechos 0x$('{0:X}' -f $peligrosos))")
        } else {
            $motivos.Add("${etiqueta}: '$nombre' ($sid) puede escribir, eliminar o cambiar permisos en $objeto (derechos 0x$('{0:X}' -f $peligrosos))")
        }
    }
}

try {
    $destino = [System.IO.Path]::GetFullPath($Ruta).TrimEnd('\')
    if ($destino -match '^[A-Za-z]:$') { $destino += '\' }

    # Cadena de carpetas: la de destino y cada superior hasta la raíz del volumen.
    $cadena = New-Object System.Collections.Generic.List[string]
    $p = $destino
    while ($p) {
        $cadena.Add($p)
        $padre = [System.IO.Path]::GetDirectoryName($p)
        if ([string]::IsNullOrEmpty($padre) -or $padre -eq $p) { break }
        $p = $padre
    }

    $existeDestino = Test-Path -LiteralPath $destino -PathType Container

    # Superiores (siempre; también las que existen cuando el destino aún no existe).
    foreach ($carpeta in $cadena) {
        if ($carpeta -eq $destino) { continue }
        if (-not (Test-Path -LiteralPath $carpeta -PathType Container)) { continue }
        $mascara = $mascaraAncestro
        # La RAÍZ del volumen (C:\) no se puede borrar ni renombrar: su derecho DELETE no permite manipular nada
        # debajo. Por eso no cuenta (Windows lo concede a Usuarios autenticados en algunos equipos). Lo demás sí.
        if ([System.IO.Path]::GetPathRoot($carpeta).TrimEnd('\') -ieq $carpeta.TrimEnd('\')) {
            $mascara = $mascaraAncestro -band (-bnot $DELETE)
        }
        Revisar-Objeto $carpeta $mascara 'Carpeta superior' $true
    }

    if ($existeDestino) {
        Revisar-Objeto $destino $mascaraCarpeta 'Carpeta de instalación' $true
        # Contenido ya existente: archivos y subcarpetas (una actualización puede reemplazarlos).
        # 3.2.6: recorrido propio que NO entra en uniones ni enlaces (Get-ChildItem -Recurse los seguía antes de
        # comprobarlos). Un punto de reanálisis se anota como motivo y no se recorre.
        $pendientes = New-Object System.Collections.Generic.Stack[string]
        $pendientes.Push($destino)
        while ($pendientes.Count -gt 0) {
            $actual = $pendientes.Pop()
            foreach ($hijo in (Get-ChildItem -LiteralPath $actual -Force)) {
                $mascara = if ($hijo.PSIsContainer) { $mascaraCarpeta } else { $mascaraArchivo }
                Revisar-Objeto $hijo.FullName $mascara 'Elemento existente' $false
                if ($hijo.PSIsContainer -and -not ($hijo.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
                    $pendientes.Push($hijo.FullName)
                }
            }
        }
    } elseif (Test-Path -LiteralPath $destino) {
        # Existe, pero NO es una carpeta (p. ej. un archivo con ese nombre): no se puede instalar aquí.
        $motivos.Add("La ruta existe y no es una carpeta: $destino")
    } else {
        # Si no existe: el instalador la crea con un ACL restringido. La comprobación de la carpeta superior
        # ya se ha hecho arriba; el instalador volverá a comprobar la carpeta creada.
        $lineas.Add("La carpeta no existe todavía: se creará con permisos restringidos.")
    }
} catch {
    $lineas.Add("No se pudo comprobar la carpeta: $($_.Exception.Message)")
    Write-Output $lineas
    Salir 2
}

if ($motivos.Count -gt 0) {
    $lineas.Add("La carpeta no es segura para XoPy (un usuario sin privilegios podría modificarla):")
    foreach ($m in $motivos) { $lineas.Add(" - $m") }
    Write-Output $lineas
    Salir 1
}
$lineas.Add("Carpeta segura: ningún usuario sin privilegios puede modificarla.")
Write-Output $lineas
Salir 0
