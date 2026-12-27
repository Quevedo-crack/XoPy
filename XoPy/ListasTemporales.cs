using System.Text;
using System.Text.RegularExpressions;

namespace XoPy;

/// <summary>
/// Listas de rutas en un archivo temporal (--lista / --list-file). La extensión del Explorador
/// crea una por cada copia grande (xopXXXX.tmp en %TEMP%) y XoPy crea las suyas con el mismo
/// formato. SOLO se leen y se borran los archivos con ese formato directamente dentro de la carpeta
/// temporal: antes, «--lista» borraba CUALQUIER archivo que se le diera, y la instancia elevada lo
/// hacía con permisos de administrador (un programa podía borrar cualquier cosa).
/// </summary>
internal static class ListasTemporales
{
    private static readonly Regex NombrePropio = new(@"^xop[0-9A-Fa-f]{1,8}\.tmp$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>¿Es un archivo de lista que creó XoPy o la extensión del Explorador?</summary>
    public static bool EsListaPropia(string ruta)
    {
        try
        {
            var completa = Path.GetFullPath(ruta);
            var carpeta = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');
            if (!string.Equals(Path.GetDirectoryName(completa)?.TrimEnd('\\'), carpeta, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!NombrePropio.IsMatch(Path.GetFileName(completa))) return false;
            if (!File.Exists(completa)) return false;
            // Un punto de reanálisis (enlace o unión) dentro de %TEMP% no es un archivo de lista.
            return (File.GetAttributes(completa) & FileAttributes.ReparsePoint) == 0;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    /// <summary>Lee las rutas de una lista propia. Si el archivo no es de XoPy, no devuelve nada.</summary>
    public static IEnumerable<string> Leer(string ruta)
    {
        if (!EsListaPropia(ruta))
        {
            FileLog.Write("--lista ignorada: no es una lista temporal de XoPy: " + ruta);
            return Array.Empty<string>();
        }
        try { return File.ReadAllLines(ruta, Encoding.UTF8); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return Array.Empty<string>(); }
    }

    /// <summary>Borra la lista SOLO si es propia. Devuelve true si se borró.</summary>
    public static bool Borrar(string ruta)
    {
        if (!EsListaPropia(ruta)) return false;
        try { File.Delete(ruta); return true; }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    /// <summary>Crea una lista propia con las rutas dadas y devuelve su ruta completa.</summary>
    public static string Crear(IEnumerable<string> rutas)
    {
        var nombre = "xop" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant() + ".tmp";
        var ruta = Path.Combine(Path.GetTempPath(), nombre);
        File.WriteAllLines(ruta, rutas, new UTF8Encoding(true));
        return ruta;
    }
}
