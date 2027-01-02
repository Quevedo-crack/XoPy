using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace XoPy;

/// <summary>
/// Unidades de red asignadas (Z:, Y:…) para el proceso elevado. Una unidad asignada en la sesión
/// normal no aparece en un proceso con UAC (token elevado) hasta cerrar sesión, así que la ruta
/// «Z:\carpeta» no existe para la instancia elevada. El proceso sin elevar la traduce a su ruta
/// UNC («\\servidor\recurso\carpeta») antes de entregarla, que sí funciona con cualquier token.
/// </summary>
internal static class RutasDeRed
{
    private const int ErrorMoreData = 234;

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, EntryPoint = "WNetGetConnectionW")]
    private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

    /// <summary>Devuelve la ruta UNC si la ruta empieza por una unidad de red; si no, la ruta tal cual.</summary>
    public static string ParaElevado(string? ruta)
    {
        if (string.IsNullOrEmpty(ruta)) return ruta ?? string.Empty;
        if (ruta.Length < 2 || ruta[1] != ':' || !char.IsLetter(ruta[0])) return ruta;
        // 3.2.6: «Z:archivo» es una ruta RELATIVA a la unidad. Convertirla daba «\\servidor\recursoarchivo». Se deja tal cual.
        if (ruta.Length > 2 && ruta[2] != '\\') return ruta;
        try
        {
            var letra = ruta.Substring(0, 2);
            var longitud = 1024;
            var remoto = new StringBuilder(longitud);
            var codigo = WNetGetConnection(letra, remoto, ref longitud);
            if (codigo == ErrorMoreData)
            {
                remoto = new StringBuilder(longitud);
                codigo = WNetGetConnection(letra, remoto, ref longitud);
            }
            if (codigo != 0) return DesdeRegistro(ruta);
            var unc = remoto.ToString().TrimEnd('\\');
            if (!unc.StartsWith(@"\\", StringComparison.Ordinal)) return ruta;
            return unc + ruta.Substring(2);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return ruta;
        }
    }

    /// <summary>
    /// Respaldo para el proceso ELEVADO: sin «EnableLinkedConnections» (solo lo activa el instalador, y
    /// necesita cerrar sesión), WNetGetConnection no ve las unidades de la sesión normal. Pero la
    /// asignación persistente queda en HKCU\Network\&lt;letra&gt; (RemotePath), y esa clave sí es la del
    /// mismo usuario desde el token elevado. Así un arrastre o un Ctrl+V de «Z:\carpeta» funciona igual.
    /// </summary>
    private static string DesdeRegistro(string ruta)
    {
        try
        {
            using var clave = Registry.CurrentUser.OpenSubKey("Network\\" + ruta[0], writable: false);
            var remota = clave?.GetValue("RemotePath") as string;
            if (string.IsNullOrEmpty(remota) || !remota.StartsWith(@"\\", StringComparison.Ordinal)) return ruta;
            return remota.TrimEnd('\\') + ruta.Substring(2);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return ruta;
        }
    }
}
