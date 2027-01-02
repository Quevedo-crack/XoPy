using System.Drawing;
using System.Runtime.InteropServices;

namespace XoPy;

/// <summary>Barra de progreso e icono de porcentaje sobre el botón de XoPy en la barra de tareas.</summary>
public static class Taskbar
{
    private static ITaskbarList3? _list;
    private static bool _failed;
    private static IntPtr _overlayIcon;
    // 3.2.6: el Icon gestionado se guarda para liberarlo con Dispose (antes se destruía el handle a mano y el
    // finalizador de Icon lo volvía a destruir: doble DestroyIcon).
    private static Icon? _overlayIconObj;
    private static string _overlayFirma = string.Empty;

    public static void SetProgress(IntPtr window, int percent, bool paused, bool error, bool running)
    {
        var list = List();
        if (list is null || window == IntPtr.Zero) return;
        try
        {
            var state = !running ? Tbpflags.NoProgress
                : error ? Tbpflags.Error
                : paused ? Tbpflags.Paused
                : Tbpflags.Normal;
            list.SetProgressState(window, state);
            if (running)
            {
                var value = (ulong)Math.Clamp(percent, 0, 100);
                list.SetProgressValue(window, value, 100);
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    public static void SetOverlay(IntPtr window, int percent, bool paused, bool error, bool dark)
    {
        var list = List();
        if (list is null || window == IntPtr.Zero) return;
        // El icono se crea como copia propia: el handle anterior se guarda y se libera al
        // final. Antes se destruía después de asignarlo y GetHicon reutilizaba el mismo
        // handle, con lo que la barra de tareas acababa mostrando el icono por defecto.
        // 3.2.6: si nada ha cambiado (mismo porcentaje, pausa, error y tema), no se recrea el icono cada 300 ms.
        var firma = $"{percent}|{paused}|{error}|{dark}";
        if (firma == _overlayFirma && _overlayIconObj is not null) return;
        var icon = Icons.PercentBadge(percent, dark, paused, error);
        var previousObj = _overlayIconObj;
        _overlayIconObj = icon;
        _overlayIcon = icon.Handle;
        _overlayFirma = firma;
        try
        {
            list.SetOverlayIcon(window, _overlayIcon, $"{percent} %");
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        // Windows copia el icono al fijarlo: el anterior ya no hace falta y se libera con Dispose.
        previousObj?.Dispose();
    }

    public static void Clear(IntPtr window)
    {
        var list = List();
        if (list is null || window == IntPtr.Zero) return;
        try
        {
            list.SetOverlayIcon(window, IntPtr.Zero, string.Empty);
            list.SetProgressState(window, Tbpflags.NoProgress);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        _overlayIconObj?.Dispose();
        _overlayIconObj = null;
        _overlayIcon = IntPtr.Zero;
        _overlayFirma = string.Empty;
    }

    private static ITaskbarList3? List()
    {
        if (_failed) return null;
        if (_list is not null) return _list;
        try
        {
            _list = (ITaskbarList3)new TaskbarInstance();
            _list.HrInit();
            return _list;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            _failed = true;
            return null;
        }
    }

    [Flags]
    private enum Tbpflags
    {
        NoProgress = 0,
        Indeterminate = 0x1,
        Normal = 0x2,
        Error = 0x4,
        Paused = 0x8
    }

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    [ClassInterface(ClassInterfaceType.None)]
    private class TaskbarInstance
    {
    }

    [ComImport]
    [Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        void SetProgressState(IntPtr hwnd, Tbpflags flags);
        void RegisterTab(IntPtr hwndTab, IntPtr hwndMdi);
        void UnregisterTab(IntPtr hwndTab);
        void SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
        void SetTabActive(IntPtr hwndTab, IntPtr hwndMdi, uint reserved);
        void ThumbBarAddButtons(IntPtr hwnd, uint count, IntPtr buttons);
        void ThumbBarUpdateButtons(IntPtr hwnd, uint count, IntPtr buttons);
        void ThumbBarSetImageList(IntPtr hwnd, IntPtr imageList);
        void SetOverlayIcon(IntPtr hwnd, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string description);
        void SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string tooltip);
        void SetThumbnailClip(IntPtr hwnd, IntPtr clip);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
