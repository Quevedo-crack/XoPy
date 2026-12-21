using System;
using System.Drawing;

namespace XoPy;

/// <summary>
/// Medidas de los diálogos según el DPI (3.1.3, P2 13). La app es PerMonitorV2: las medidas fijas en píxeles
/// (altura de pestaña, mínimos) deben escalarse con el DPI del monitor, o a 150/200 % el texto de las pestañas
/// se corta. Pura, para probarla.
/// </summary>
internal static class EscalaDialogos
{
    /// <summary>Píxeles pensados para 100 % (96 DPI) llevados al DPI indicado.</summary>
    public static int Px(int pxAl100, int dpi)
    {
        var d = dpi <= 0 ? 96 : dpi;
        return (int)Math.Round(pxAl100 * d / 96.0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Mínimo de un diálogo que nunca supera el área de trabajo (con un margen), para que sus botones
    /// no queden bajo la barra de tareas en pantallas pequeñas o a escalas altas.
    /// </summary>
    public static Size MinimoEnArea(Size minimo, Rectangle area, int margen)
    {
        var ancho = Math.Max(1, Math.Min(minimo.Width, area.Width - margen));
        var alto = Math.Max(1, Math.Min(minimo.Height, area.Height - margen));
        return new Size(ancho, alto);
    }
}
