using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace XoPy;

/// <summary>
/// Cambios de estado de la ventana principal hechos en UNA sola llamada a Windows.
///
/// 3.1.7: al pasar de maximizada a la vista reducida, el código hacía WindowState = Normal y después
/// asignaba Bounds. Windows restauraba primero el tamaño GRANDE de la ventana (se veía un instante) y
/// luego la encogía: el «sale grande y luego se encoge» que reportó el usuario. SetWindowPlacement cambia
/// el estado y el rectángulo normal a la vez, así que la ventana aparece ya con el tamaño final.
/// </summary>
internal static class VentanaNativa
{
    private const uint SwShowNormal = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct PuntoNativo
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectanguloNativo
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ColocacionNativa
    {
        public uint Length;
        public uint Flags;
        public uint ShowCmd;
        public PuntoNativo MinPosition;
        public PuntoNativo MaxPosition;
        public RectanguloNativo NormalPosition;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref ColocacionNativa lpwndpl);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPlacement(IntPtr hWnd, ref ColocacionNativa lpwndpl);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    /// <summary>
    /// Si la ventana está a la vista y maximizada (o minimizada), la pasa a normal con el rectángulo
    /// dado en una sola operación. Devuelve false si no se pudo (el llamador usa el camino de siempre)
    /// o si la ventana está oculta: ahí se usa el camino de siempre, que ya se probó en la bandeja.
    /// </summary>
    public static bool PasarANormalEn(IntPtr hwnd, Rectangle rectangulo)
    {
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd)) return false;
        var colocacion = new ColocacionNativa { Length = (uint)Marshal.SizeOf<ColocacionNativa>() };
        if (!GetWindowPlacement(hwnd, ref colocacion)) return false;
        colocacion.ShowCmd = SwShowNormal;
        colocacion.NormalPosition = new RectanguloNativo
        {
            Left = rectangulo.Left,
            Top = rectangulo.Top,
            Right = rectangulo.Right,
            Bottom = rectangulo.Bottom
        };
        return SetWindowPlacement(hwnd, ref colocacion);
    }
}
