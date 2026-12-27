using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace XoPy;

/// <summary>
/// Errores que el código da por buenos (best-effort: borrar un temporal, leer una preferencia opcional…)
/// y que ya no se tragan en silencio. La PRIMERA vez que falla cada sitio se anota en el registro con su
/// archivo y su línea; las siguientes solo se cuentan, para no escribir en disco en cada repetición.
/// No usar en el gancho de teclado (ShellPasteHook): allí no se escribe en disco.
/// </summary>
internal static class Ignorados
{
    private static readonly ConcurrentDictionary<string, int> Veces = new();

    internal static void Registrar(Exception error,
        [CallerFilePath] string archivo = "", [CallerLineNumber] int linea = 0)
    {
        var sitio = Path.GetFileName(archivo) + ":" + linea.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Veces.AddOrUpdate(sitio, 1, (_, previas) => previas + 1) == 1)
            FileLog.Anotar("Error ignorado en " + sitio, error);
    }
}
