using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace XoPy;

/// <summary>
/// 3.1.5: ARRASTRE DESDE EL EXPLORADOR HACIA XOPY ELEVADO POR EL CANAL CLÁSICO (WM_DROPFILES).
/// XoPy corre elevado y el Explorador no: UIPI bloquea el arrastre OLE. El canal clásico se
/// permite con ChangeWindowMessageFilter (a todo el proceso, al arrancar) y con DragAcceptFiles en
/// la ventana y sus controles. Los controles NO tienen AllowDrop: un destino OLE debajo del cursor
/// taparía al canal clásico. La lista solo activa AllowDrop durante un arrastre interno.
/// </summary>
internal static class ArrastreClasico
{
    internal const int WM_DROPFILES = 0x0233;
    internal const int WM_COPYDATA = 0x004A;
    internal const int WM_COPYGLOBALDATA = 0x0049;

    private const uint MSGFLT_ADD = 1;
    private const uint CabeceraSinLimite = 0xFFFFFFFF;
    private const int TamanoBuffer = 32768;
    private const int WS_EX_ACCEPTFILES = 0x00000010;
    private const int GWL_EXSTYLE = -20;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilter(uint message, uint dwFlag);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr hWnd, bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);

    /// <summary>
    /// (a) Al arrancar, antes de crear ninguna ventana: permite a todo el proceso recibir los mensajes de
    /// arrastre y copia que llegan de procesos sin elevar (el Explorador). Registra cada resultado.
    /// </summary>
    internal static void PermitirMensajesEnProceso()
    {
        foreach (var mensaje in new uint[] { WM_DROPFILES, WM_COPYDATA, WM_COPYGLOBALDATA })
        {
            try
            {
                var ok = ChangeWindowMessageFilter(mensaje, MSGFLT_ADD);
                var error = ok ? 0 : Marshal.GetLastWin32Error();
                // (d) Registro del resultado de cada filtro (BOOL y GetLastWin32Error).
                FileLog.Write($"Arrastre UIPI (proceso): ChangeWindowMessageFilter 0x{mensaje:X4} = {ok}" +
                              (ok ? string.Empty : $", error {error}"));
            }
            catch (Exception ex)
            {
                FileLog.Write($"Arrastre UIPI (proceso): no se pudo llamar a ChangeWindowMessageFilter 0x{mensaje:X4}: {ex.Message}");
            }
        }
    }

    /// <summary>(b)/(c) Acepta archivos por el canal clásico en esta ventana o control. Se llama al crear el handle.</summary>
    internal static void Aceptar(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try { DragAcceptFiles(hwnd, true); }
        catch (Exception ex) { FileLog.Write($"Arrastre clásico: DragAcceptFiles falló: {ex.Message}"); }
    }

    /// <summary>¿La ventana tiene activado el canal de archivos (WS_EX_ACCEPTFILES)?</summary>
    internal static bool Acepta(IntPtr hwnd) => hwnd != IntPtr.Zero && (GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_ACCEPTFILES) != 0;

    /// <summary>¿El punto de destino es la ventana raíz o uno de sus controles?</summary>
    internal static bool EsDeEsta(IntPtr raiz, IntPtr hwnd) => raiz != IntPtr.Zero && (hwnd == raiz || IsChild(raiz, hwnd));

    /// <summary>
    /// (b) Lee las rutas de un WM_DROPFILES (DragQueryFileW con búfer de 32768) y libera el identificador
    /// con DragFinish, siempre. Registra cuántas rutas llegaron.
    /// </summary>
    internal static List<string> LeerYCerrar(IntPtr hDrop)
    {
        var rutas = new List<string>();
        try
        {
            var total = DragQueryFileW(hDrop, CabeceraSinLimite, null, 0);
            var buffer = new StringBuilder(TamanoBuffer);
            for (uint indice = 0; indice < total; indice++)
            {
                buffer.Clear();
                var largo = DragQueryFileW(hDrop, indice, buffer, (uint)TamanoBuffer);
                if (largo > 0) rutas.Add(buffer.ToString(0, (int)largo));
            }
            // (d) Cada WM_DROPFILES queda en el registro con su número de rutas.
            FileLog.Ahora($"Arrastre clásico (WM_DROPFILES): {total} elemento(s) recibidos, {rutas.Count} ruta(s) leídas.");
        }
        catch (Exception ex)
        {
            FileLog.Write($"Arrastre clásico: error al leer las rutas: {ex.Message}");
        }
        finally
        {
            try { DragFinish(hDrop); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        return rutas;
    }

    /// <summary>
    /// Filtro de mensajes del proceso: captura el WM_DROPFILES que va a una ventana nuestra, esté donde esté
    /// (formulario o control hijo), antes de que llegue a su WndProc.
    /// </summary>
    internal sealed class Filtro : IMessageFilter
    {
        private readonly Func<IntPtr, bool> _esNuestra;
        private readonly Action<IntPtr> _alRecibir;

        public Filtro(Func<IntPtr, bool> esNuestra, Action<IntPtr> alRecibir)
        {
            _esNuestra = esNuestra;
            _alRecibir = alRecibir;
        }

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != WM_DROPFILES) return false;
            if (!_esNuestra(m.HWnd)) return false;
            _alRecibir(m.WParam);
            return true;
        }
    }
}
