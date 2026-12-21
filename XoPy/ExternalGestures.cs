namespace XoPy;

/// <summary>
/// ANTI-ECO POR GESTO (3.1.3, P2 10). Un mismo gesto del usuario (una pulsación de Ctrl+V que llega por el gancho
/// y por el Explorador, o un mismo arrastre que llega dos veces) lleva la MISMA clave de gesto. Un gesto nuevo
/// lleva una clave nueva, aunque sean los mismos archivos, el mismo destino y la misma operación.
/// <para>
/// Esto sustituye a la firma «mismos archivos en menos de 3 segundos», que rechazaba dos pegados intencionados
/// seguidos y un reintento tras cancelar. Sin clave no hay nada que correlacionar: la petición se acepta.
/// </para>
/// </summary>
internal sealed class ExternalGestureGate
{
    /// <summary>Número máximo de gestos recordados. Pasado este número se olvidan los más antiguos.</summary>
    public const int Capacidad = 256;

    private readonly object _gate = new();
    private readonly Queue<string> _orden = new();
    private readonly HashSet<string> _vistos = new(StringComparer.Ordinal);

    /// <summary>
    /// Devuelve true si el gesto se atiende ahora (la primera vez que se ve su clave). False si es el eco de un gesto
    /// ya atendido. Sin clave devuelve siempre true.
    /// </summary>
    public bool TryClaim(string? gestureKey)
    {
        if (string.IsNullOrEmpty(gestureKey)) return true;
        lock (_gate)
        {
            if (!_vistos.Add(gestureKey)) return false;
            _orden.Enqueue(gestureKey);
            while (_orden.Count > Capacidad) _vistos.Remove(_orden.Dequeue());
            return true;
        }
    }
}
