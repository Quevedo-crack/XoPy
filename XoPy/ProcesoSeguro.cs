using System.Diagnostics;

namespace XoPy;

/// <summary>
/// Lanza un proceso SIN dejar abierto su handle. <see cref="Process.Start(ProcessStartInfo)"/> devuelve un
/// objeto que hay que disponer; si se descarta, cada lanzamiento deja un handle del sistema colgado. Disponer
/// el objeto NO mata el proceso. Los errores de arranque siguen saliendo como excepción, igual que antes.
/// </summary>
internal static class ProcesoSeguro
{
    public static bool Lanzar(ProcessStartInfo info)
    {
        using var proceso = Process.Start(info);
        return proceso is not null;
    }
}
