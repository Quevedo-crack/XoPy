namespace XoPy;

/// <summary>
/// Reparto de columnas de la lista (3.2.4). Pura: no toca Windows Forms, para poder probarla.
/// </summary>
internal static class ReparteColumnas
{
    /// <summary>
    /// Índice de la última columna visible, contando desde <paramref name="desde"/> hacia la izquierda,
    /// que el usuario NO ha fijado a mano. Es la que absorbe el espacio sobrante al cambiar el tamaño de la
    /// ventana. Si todas las de la derecha están fijadas, lo absorbe SIEMPRE la columna de nombre (0), esté o no
    /// fijada: así cada cambio de tamaño ajusta la lista y nunca queda un hueco en blanco (captura 172).
    /// Devuelve -1 solo si la columna de nombre no existe.
    /// </summary>
    /// <param name="desde">Índice por el que se empieza a mirar (la última columna visible).</param>
    /// <param name="anchos">Ancho actual de cada columna (0 = oculta).</param>
    /// <param name="manuales">Ancho fijado por el usuario para cada columna (0 = reparto automático).</param>
    public static int UltimaLibre(int desde, IReadOnlyList<int> anchos, IReadOnlyList<int> manuales)
    {
        for (var index = Math.Min(desde, anchos.Count - 1); index >= 0; index--)
        {
            if (anchos[index] <= 0) continue;
            var fijada = index < manuales.Count && manuales[index] > 0;
            if (!fijada) return index;
        }
        // Todas las de la derecha están fijadas por el usuario: el sobrante va a la columna de nombre,
        // aunque esté fijada, para que la lista SIEMPRE se ajuste al cambiar de tamaño.
        return anchos.Count > 0 && anchos[0] > 0 ? 0 : -1;
    }
}
