namespace XoPy;

/// <summary>
/// 3.2.5: decide si una cola cargada desde archivo debe quedar PARADA en Trabajos (botón «Reanudar»).
/// Pura, para poder probarla. Queda parada si hay archivos ya copiados y otros pendientes.
/// </summary>
public static class ParadaDeCola
{
    /// <param name="archivos">Estado de cada archivo de la cola (las carpetas no cuentan).</param>
    /// <param name="destino">Destino de la cola; sin destino no hay nada que reanudar.</param>
    public static bool DebeQuedarParada(IEnumerable<ItemState> archivos, string? destino)
    {
        if (string.IsNullOrWhiteSpace(destino)) return false;
        var estados = archivos.ToList();
        var hayCopiados = estados.Contains(ItemState.Completed);
        var faltan = estados.Any(estado => estado is ItemState.Pending or ItemState.Cancelled or ItemState.Paused);
        return hayCopiados && faltan;
    }
}
