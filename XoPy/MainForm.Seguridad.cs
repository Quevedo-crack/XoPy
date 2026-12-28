using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace XoPy;

/// <summary>
/// REVISIÓN 3.1.2 (1): permisos UIPI para el arrastre desde el Explorador hacia la ventana elevada.
/// El filtro de WM_DROPFILES/WM_COPYDATA/WM_COPYGLOBALDATA (MainForm.Queue.cs) no cubre el canal OLE del
/// arrastre de archivos: Windows lo entrega por la ventana del hilo de la interfaz de OLE
/// («OleMainThreadWndClass»). Esta clase le aplica el mismo permiso. No se quita la ejecución como administrador.
/// No verificado en Windows: requiere prueba manual de arrastre desde el Explorador.
/// </summary>
internal static class ArrastreUipi
{
    internal const string ClaseVentanaOle = "OleMainThreadWndClass";
    internal static readonly uint[] Mensajes = { 0x0233 /* WM_DROPFILES */, 0x004A /* WM_COPYDATA */, 0x0049 /* WM_COPYGLOBALDATA */ };
    private const uint MSGFLT_ALLOW = 1;

    private delegate bool EnumWndProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint message, uint action, IntPtr changeInfo);

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint threadId, EnumWndProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>Aplica el permiso a la ventana OLE del hilo actual (el de la interfaz). Nunca lanza.</summary>
    internal static void PermitirEnHiloActual()
    {
        // DIAGNÓSTICO (arrastre elevado, pendiente de prueba física): se registra si la ventana OLE existe y si
        // Windows acepta cada filtro. Antes el resultado se ignoraba y no había forma de saber si el permiso surtió efecto.
        var ventanasOle = 0;
        var fallos = new List<string>();
        try
        {
            EnumThreadWindows(GetCurrentThreadId(), (hwnd, _) =>
            {
                var clase = new StringBuilder(256);
                if (GetClassName(hwnd, clase, clase.Capacity) > 0 && clase.ToString() == ClaseVentanaOle)
                {
                    ventanasOle++;
                    foreach (var mensaje in Mensajes)
                        if (!ChangeWindowMessageFilterEx(hwnd, mensaje, MSGFLT_ALLOW, IntPtr.Zero))
                            fallos.Add($"msg 0x{mensaje:X4} error {Marshal.GetLastWin32Error()}");
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            FileLog.Anotar("filtro UIPI de la ventana OLE", ex);
            return;
        }
        FileLog.Write($"Arrastre UIPI: ventana OLE del hilo={ventanasOle}; " +
                      (fallos.Count == 0 ? "filtros aceptados" : "fallos: " + string.Join(", ", fallos)));
    }

    /// <summary>¿El proceso actual corre elevado? Solo para el registro de diagnóstico.</summary>
    internal static bool EsElevada()
    {
        try
        {
            using var identidad = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identidad)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }
}

/// <summary>Reglas de seguridad de la ventana elevada que tocan la tubería (revisión 3.1.2).</summary>
public sealed partial class MainForm
{
    /// <summary>
    /// REVISIÓN 3.1.2 (P2-9): menú del rayo (clic derecho). Permite volver a AUTOMÁTICO tras elegir a mano.
    /// El clic normal sigue siendo el interruptor manual de siempre.
    /// </summary>
    private void WireMultiThreadMenu()
    {
        var menu = new ContextMenuStrip();
        // AUTOMÁTICO: XoPy recomienda cuántos archivos a la vez según los discos, sin pasar del máximo.
        // FORZAR MÁXIMO: el valor guardado de Preferencias, sin ajuste automático.
        // DESACTIVADO: un archivo cada vez.
        var automatico = new ToolStripMenuItem("Automático", null, (_, _) => SetMultiThreadMode(true, true));
        var forzar = new ToolStripMenuItem("Forzar máximo configurado", null, (_, _) => SetMultiThreadMode(false, true));
        var desactivado = new ToolStripMenuItem("Multihilo desactivado", null, (_, _) => SetMultiThreadMode(false, false));
        menu.Items.AddRange(new ToolStripItem[] { automatico, forzar, desactivado });
        _multiThreadButton.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            automatico.Checked = _settings.MultiThreadAuto;
            forzar.Checked = !_settings.MultiThreadAuto && _settings.MultiThreadCopy;
            desactivado.Checked = !_settings.MultiThreadAuto && !_settings.MultiThreadCopy;
            menu.Show(Cursor.Position);
        };
    }

    /// <summary>
    /// Fija el modo del multihilo (automático o manual) y lo aplica EN CALIENTE a las copias en marcha.
    /// En automático el número es el de Preferencias; el modo solo decide si se enciende.
    /// </summary>
    private void SetMultiThreadMode(bool auto, bool on)
    {
        _settings.MultiThreadAuto = auto;
        _settings.MultiThreadCopy = on;
        _autoMultiOn = on;
        SaveSettingsFile();
        foreach (var engine in _engines.Values.Where(engine => engine.IsRunning).ToList())
        {
            try { engine.ApplyMultiThreadMode(auto, on); }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        UpdateMultiThreadButton();
        SetStatus(auto
            ? $"Varios archivos a la vez: automático (XoPy recomienda; nunca más de {Math.Max(1, _settings.Parallelism)}, el máximo de Preferencias)."
            : on
                ? $"Varios archivos a la vez: encendido (hasta {Math.Max(1, _settings.Parallelism)}, los de Preferencias)."
                : "Varios archivos a la vez: apagado, un archivo cada vez.");
    }

    /// <summary>
    /// Destinos extra que la ventana elevada YA tiene guardados. Lo llama el hilo de la tubería: se copia
    /// la lista con cuidado, porque la interfaz puede estar modificándola.
    /// </summary>
    internal IReadOnlyList<string> DestinosExtraGuardados()
    {
        try { return _settings.ExtraDestinations.ToArray(); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return Array.Empty<string>(); }
    }

    /// <summary>
    /// «Mover» pedido desde fuera (tubería): la ventana elevada pide confirmación al usuario, siempre en
    /// el hilo de la interfaz. Sin respuesta afirmativa no se mueve nada.
    /// </summary>
    internal Task<bool> ConfirmarMoverDesdeTuberiaAsync(StartupRequest request)
    {
        var respuesta = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Preguntar()
        {
            try
            {
                var texto = $"Otro programa pide MOVER {request.Paths.Count} elemento(s) a «{request.Destination ?? "la carpeta indicada"}».\n\n" +
                            "Los originales se borrarán una vez copiados. ¿Quieres continuar?";
                var eleccion = XoMessage.Show(this, texto, "XoPy", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                respuesta.TrySetResult(eleccion == DialogResult.Yes);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); respuesta.TrySetResult(false); }
        }
        if (IsDisposed) respuesta.TrySetResult(false);
        else if (InvokeRequired)
        {
            try { BeginInvoke(new Action(Preguntar)); }
            catch (ObjectDisposedException) { respuesta.TrySetResult(false); }
            catch (InvalidOperationException) { respuesta.TrySetResult(false); }
        }
        else Preguntar();
        return respuesta.Task;
    }
}
