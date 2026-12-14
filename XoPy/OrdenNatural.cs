using System.Runtime.InteropServices;

namespace XoPy;

/// <summary>
/// Orden «natural» de Windows (el del Explorador): «archivo2» va antes que «archivo10». Es el orden
/// normal de una carpeta y el que tienen por defecto las vistas que no son la cola de copia.
/// </summary>
internal static class OrdenNatural
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string first, string second);

    private static bool _sinShlwapi;

    public static int Comparar(string? a, string? b)
    {
        a ??= string.Empty;
        b ??= string.Empty;
        if (!_sinShlwapi)
        {
            try { return StrCmpLogicalW(a, b); }
            catch (DllNotFoundException) { _sinShlwapi = true; }
            catch (EntryPointNotFoundException) { _sinShlwapi = true; }
        }
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
