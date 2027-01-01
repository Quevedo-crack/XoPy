using System;
using System.Drawing;

namespace XoPy;

/// <summary>
/// Geometría de la ventana frente a los monitores (3.1.3, P2 12). Pura: no toca Windows Forms ni la pantalla,
/// para poder probarla. La app es PerMonitorV2, así que todas las coordenadas son píxeles físicos.
/// </summary>
internal static class GeometriaVentana
{
    /// <summary>
    /// Devuelve el rectángulo donde se coloca la ventana: el monitor que contiene (o cubre más) la posición
    /// guardada; si ninguno la cubre (monitor desconectado, cambio de resolución o de escala), el primario.
    /// El tamaño se recorta al área del monitor elegido y la posición se mete entera dentro de ella.
    /// </summary>
    /// <param name="deseado">Posición y tamaño que se quieren (la posición guardada y el tamaño decidido).</param>
    /// <param name="areas">Áreas de trabajo de todos los monitores conectados.</param>
    /// <param name="primaria">Área de trabajo del monitor primario (respaldo).</param>
    public static Rectangle EnMonitor(Rectangle deseado, Rectangle[] areas, Rectangle primaria)
    {
        var area = Elegir(deseado, areas, primaria);
        var ancho = Math.Max(1, Math.Min(deseado.Width, area.Width));
        var alto = Math.Max(1, Math.Min(deseado.Height, area.Height));
        var x = Math.Clamp(deseado.X, area.Left, Math.Max(area.Left, area.Right - ancho));
        var y = Math.Clamp(deseado.Y, area.Top, Math.Max(area.Top, area.Bottom - alto));
        return new Rectangle(x, y, ancho, alto);
    }

    /// <summary>
    /// 3.2.3: tamaño de la vista COMPLETA al volver desde la banda. Reglas:
    ///  · si el usuario cambió el ancho de la banda (más de 2 px respecto al que tenía al entrar), se respeta ese ancho;
    ///  · si no lo cambió (o no se conoce), vuelve el ancho guardado de la vista completa (si lo hay);
    ///  · el alto es el guardado, o el actual si no hay ninguno, nunca por debajo del 560;
    ///  · nunca por debajo del mínimo de la vista completa.
    /// </summary>
    /// <param name="anchoActual">Ancho de la ventana ahora (en la banda).</param>
    /// <param name="altoActual">Alto de la ventana ahora (en la banda).</param>
    /// <param name="anchoAlEntrar">Ancho que tenía la banda al entrar (0 si no se sabe).</param>
    /// <param name="anchoGuardado">Ancho de la vista completa guardado (0 si no hay).</param>
    /// <param name="altoGuardado">Alto de la vista completa guardado (0 si no hay).</param>
    /// <param name="minimoAncho">Mínimo de ancho de la vista completa.</param>
    /// <param name="minimoAlto">Mínimo de alto de la vista completa.</param>
    public static Size VistaCompletaAlVolver(int anchoActual, int altoActual, int anchoAlEntrar,
        int anchoGuardado, int altoGuardado, int minimoAncho, int minimoAlto)
    {
        var cambiado = anchoAlEntrar > 0 && Math.Abs(anchoActual - anchoAlEntrar) > 2;
        var ancho = cambiado || anchoGuardado <= 0 ? anchoActual : anchoGuardado;
        var alto = altoGuardado > 0 ? altoGuardado : Math.Max(560, altoActual);
        return new Size(Math.Max(minimoAncho, ancho), Math.Max(minimoAlto, alto));
    }

    /// <summary>Monitor que contiene el punto superior izquierdo, o el de mayor solapamiento con la ventana.</summary>
    public static Rectangle Elegir(Rectangle deseado, Rectangle[] areas, Rectangle primaria)
    {
        if (areas is null || areas.Length == 0) return primaria;
        foreach (var area in areas)
            if (area.Contains(new Point(deseado.Left, deseado.Top))) return area;

        Rectangle mejor = Rectangle.Empty;
        long mejorSolape = 0;
        foreach (var area in areas)
        {
            var cruce = Rectangle.Intersect(area, deseado);
            long solape = (long)cruce.Width * cruce.Height;
            if (solape > mejorSolape) { mejorSolape = solape; mejor = area; }
        }
        return mejorSolape > 0 ? mejor : primaria;
    }
}
