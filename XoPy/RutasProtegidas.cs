using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace XoPy;

/// <summary>
/// Carpetas que un usuario normal NO puede escribir (Windows, Archivos de programa, ProgramData, las
/// carpetas de inicio comunes y los perfiles de OTROS usuarios). XoPy siempre corre elevado, así que
/// copiar ahí escribe con permisos de administrador y hay que pedir confirmación antes.
///
/// La decisión se toma sobre la RUTA REAL, no sobre el texto que escribió el usuario: una unión
/// (mklink /J), un enlace simbólico, un «subst», un nombre corto (PROGRA~1), un prefijo \\?\ o
/// \\.\ o \\localhost\C$ apuntan a la misma carpeta protegida. Se resuelve con GetFinalPathNameByHandle
/// sobre la carpeta existente más cercana. Si la ruta real no se puede saber, se considera protegida.
/// Pendiente: comprobar permisos reales con AccessCheck sobre el token sin elevar; hoy se decide por ruta.
/// </summary>
internal static class RutasProtegidas
{
    public static bool EsProtegida(string ruta)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(ruta)) return false;

            // \\localhost\C$ y \\NOMBRE\C$ son ESTE equipo: se tratan como C:\.
            var local = DeRecursoAdministrativoLocal(ruta) ?? ruta;
            var conPrefijo = local.StartsWith(@"\\?\", StringComparison.Ordinal) || local.StartsWith(@"\\.\", StringComparison.Ordinal);
            var sinPrefijo = QuitarPrefijoDispositivo(local);
            if (sinPrefijo.StartsWith(@"\\", StringComparison.Ordinal))
                return false; // recursos de red: el permiso lo decide el servidor, no esta regla

            // Un prefijo de dispositivo que no es una letra de unidad ni un recurso de red
            // (\\?\Volume{...}, \\?\GLOBALROOT\...) no se puede comparar: ante la duda, protegida.
            if (conPrefijo && !EsRutaConLetra(sinPrefijo)) return true;

            var completa = Quitar(Path.GetFullPath(sinPrefijo));
            if (Protegida(completa)) return true;

            // Unidad de red asignada: resolverla pasaría por la red (puede tardar o colgarse). No es una
            // carpeta local protegida, así que basta la comparación de texto.
            var raiz = Path.GetPathRoot(completa);
            if (!string.IsNullOrEmpty(raiz) && raiz.Length == 3 && new DriveInfo(raiz).DriveType == DriveType.Network)
                return false;

            var real = RutaReal(completa);
            // Ninguna carpeta existente (unidad desconectada, por ejemplo): no hay nada que una unión pueda
            // apuntar, y la comparación de texto ya se hizo arriba.
            if (real is null) return false;
            if (real.StartsWith(@"\\", StringComparison.Ordinal)) return false; // resulta ser una red
            if (!EsRutaConLetra(real)) return true;                               // volumen sin letra: ante la duda
            return Protegida(Quitar(real));
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return true;
        }
    }

    /// <summary>
    /// ¿La carpeta de destino, YA RESUELTA a través de uniones, enlaces y subst, sigue dentro de la raíz
    /// del destino que el usuario eligió? Si una subcarpeta (App\Plugins) es una unión a otro sitio, la
    /// escritura saldría de la raíz confirmada: se niega. Un destino en red no se puede resolver aquí y
    /// se da por bueno (lo decide el servidor). Ante cualquier fallo, false.
    /// </summary>
    public static bool EstaDentroDeRaiz(string carpeta, string raiz)
    {
        try
        {
            var realRaiz = RutaRealParaComparar(raiz);
            var realCarpeta = RutaRealParaComparar(carpeta);
            if (realRaiz is null || realCarpeta is null) return false;
            if (realRaiz.StartsWith(@"\\", StringComparison.Ordinal)) return true;
            if (realCarpeta.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            return Dentro(Quitar(realCarpeta), Quitar(realRaiz));
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return false;
        }
    }

    /// <summary>Ruta final de una carpeta (o archivo) que puede no existir todavía. Null si no se sabe.</summary>
    private static string? RutaRealParaComparar(string ruta)
    {
        if (string.IsNullOrWhiteSpace(ruta)) return null;
        var local = DeRecursoAdministrativoLocal(ruta) ?? ruta;
        var sinPrefijo = QuitarPrefijoDispositivo(local);
        if (sinPrefijo.StartsWith(@"\\", StringComparison.Ordinal)) return sinPrefijo;
        var completa = Quitar(Path.GetFullPath(sinPrefijo));
        var raizUnidad = Path.GetPathRoot(completa);
        // Unidad de red asignada: resolverla pasaría por la red. La comparación de texto basta.
        if (!string.IsNullOrEmpty(raizUnidad) && raizUnidad.Length == 3 && new DriveInfo(raizUnidad).DriveType == DriveType.Network)
            return completa;
        return RutaReal(completa);
    }

    /// <summary>¿Está dentro de una de las carpetas protegidas (ruta ya completa y sin enlaces)?</summary>
    private static bool Protegida(string completa)
    {
        foreach (var raiz in RaicesProtegidas())
            if (Dentro(completa, raiz)) return true;

        var usuarios = Quitar(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Users"));
        if (Dentro(completa, usuarios))
        {
            // Lo propio y el perfil público se escriben sin privilegios; el resto de perfiles, no.
            var propio = Quitar(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            var publico = Path.Combine(usuarios, "Public");
            return !Dentro(completa, propio) && !Dentro(completa, publico);
        }
        return false;
    }

    /// <summary>
    /// La ruta real de una carpeta (o de un archivo) que puede no existir todavía: se sube hasta la
    /// carpeta existente más cercana, se resuelve (uniones, subst, nombres cortos) y se vuelven a
    /// añadir los nombres que faltan. Null si no se puede resolver.
    /// </summary>
    private static string? RutaReal(string completa)
    {
        var resto = new List<string>();
        var actual = completa;
        while (true)
        {
            var resuelta = ResolverExistente(actual);
            if (resuelta is not null)
            {
                for (var i = resto.Count - 1; i >= 0; i--) resuelta = Path.Combine(resuelta, resto[i]);
                return resuelta;
            }
            var padre = Path.GetDirectoryName(actual);
            if (string.IsNullOrEmpty(padre) || string.Equals(padre, actual, StringComparison.OrdinalIgnoreCase))
                return null;
            resto.Add(Path.GetFileName(actual));
            actual = padre;
        }
    }

    /// <summary>Ruta final (con letra de unidad) de un elemento que EXISTE, o null si no existe o no se puede abrir.</summary>
    private static string? ResolverExistente(string ruta)
    {
        // Rutas largas: el prefijo \\?\ hace falta para abrirlas.
        var abrir = ruta.Length >= 240 && EsRutaConLetra(ruta) ? @"\\?\" + ruta : ruta;
        using var handle = CreateFileW(abrir, FileReadAttributes, FileShareAll, IntPtr.Zero, OpenExisting,
            FileFlagBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var buffer = new StringBuilder(1024);
        var tamano = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, VolumeNameDos);
        if (tamano == 0) return null;
        if (tamano >= buffer.Capacity)
        {
            buffer = new StringBuilder((int)tamano);
            tamano = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, VolumeNameDos);
            if (tamano == 0) return null;
        }
        return QuitarPrefijoDispositivo(buffer.ToString());
    }

    /// <summary>\\localhost\C$\x → C:\x (y lo mismo con el nombre del equipo o 127.0.0.1). Null si no es eso.</summary>
    private static string? DeRecursoAdministrativoLocal(string ruta)
    {
        if (!ruta.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        if (ruta.StartsWith(@"\\?\", StringComparison.Ordinal) || ruta.StartsWith(@"\\.\", StringComparison.Ordinal)) return null;
        var partes = ruta.Substring(2).Split('\\', 3);
        if (partes.Length < 2) return null;
        var host = partes[0];
        var recurso = partes[1];
        var esEsteEquipo = host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                           || host == "127.0.0.1"
                           || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        if (!esEsteEquipo) return null;
        if (recurso.Length != 2 || recurso[1] != '$' || !char.IsLetter(recurso[0])) return null;
        var resto = partes.Length > 2 ? partes[2] : string.Empty;
        return recurso[0] + ":\\" + resto;
    }

    /// <summary>Quita \\?\, \\.\ y \\?\UNC\ (dejando \\servidor\recurso).</summary>
    private static string QuitarPrefijoDispositivo(string ruta)
    {
        if (ruta.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + ruta.Substring(8);
        if (ruta.StartsWith(@"\\?\", StringComparison.Ordinal) || ruta.StartsWith(@"\\.\", StringComparison.Ordinal))
            return ruta.Substring(4);
        return ruta;
    }

    private static bool EsRutaConLetra(string ruta) =>
        ruta.Length >= 3 && char.IsLetter(ruta[0]) && ruta[1] == ':' && ruta[2] == '\\';

    private static IEnumerable<string> RaicesProtegidas()
    {
        var candidatas = new[]
        {
            Environment.GetEnvironmentVariable("SystemRoot"),
            Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
            Environment.GetEnvironmentVariable("ProgramW6432"),
            Environment.GetEnvironmentVariable("ProgramData"),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        };
        foreach (var raiz in candidatas)
        {
            if (string.IsNullOrWhiteSpace(raiz)) continue;
            yield return Quitar(Path.GetFullPath(raiz));
        }
    }

    private static string Quitar(string ruta) => ruta.TrimEnd('\\');

    private static bool Dentro(string ruta, string carpeta)
    {
        if (string.IsNullOrEmpty(carpeta)) return false;
        return string.Equals(ruta, carpeta, StringComparison.OrdinalIgnoreCase)
               || ruta.StartsWith(carpeta + "\\", StringComparison.OrdinalIgnoreCase);
    }

    // ── Win32 ──────────────────────────────────────────────────────────────────────────────
    private const uint FileReadAttributes = 0x80;
    private const uint FileShareAll = 0x1 | 0x2 | 0x4;      // lectura, escritura y borrado
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000; // necesario para abrir carpetas
    private const uint VolumeNameDos = 0;                    // letra de unidad, no \\?\Volume{...}

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFileW(string nombre, uint acceso, uint compartido, IntPtr seguridad,
        uint creacion, uint flags, IntPtr plantilla);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetFinalPathNameByHandleW")]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle archivo, StringBuilder ruta, uint tamano, uint flags);
}
