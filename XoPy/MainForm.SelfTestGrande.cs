using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace XoPy;

public sealed partial class MainForm
{
    /// <summary>
    /// Medición del bloqueo con carpetas grandes (captura 113): 60.000 archivos reales en 150 carpetas.
    /// Un temporizador de latido en el hilo de la ventana mide el hueco MÁXIMO sin atender mensajes
    /// (eso es «No responde»), al añadir la carpeta y al volver a añadirla. Además mide cada rutina
    /// del tic con la lista llena. Falla si algún hueco pasa de 5 s.
    /// </summary>
    private async Task<bool> RunGrandeSelfTestAsync(string reportPath)
    {
        var report = new List<string>();
        var ok = true;
        var carpeta = Path.Combine(Path.GetTempPath(), "xopy-grande-" + Guid.NewGuid().ToString("N")[..8]);
        var destino = Path.Combine(Path.GetTempPath(), "xopy-grande-destino-" + Guid.NewGuid().ToString("N")[..8]);
        var listaAntes = _activeList;
        TransferList? lista = null;
        System.Windows.Forms.Timer? latido = null;
        try
        {
            var sw = Stopwatch.StartNew();
            await Task.Run(() =>
            {
                var buffer = new byte[1024];
                for (var d = 0; d < 150; d++)
                {
                    var dir = Path.Combine(carpeta, "C" + d);
                    Directory.CreateDirectory(dir);
                    for (var f = 0; f < 400; f++) File.WriteAllBytes(Path.Combine(dir, "f" + f + ".bin"), buffer);
                }
            });
            report.Add("crear_60000_ms=" + sw.ElapsedMilliseconds);

            // Latido: cada 10 ms en el hilo de la ventana. Si el hilo se bloquea, el hueco crece.
            double maxGap = 0;
            long ultimo = Stopwatch.GetTimestamp();
            latido = new System.Windows.Forms.Timer { Interval = 10 };
            latido.Tick += (_, _) =>
            {
                var now = Stopwatch.GetTimestamp();
                var gap = (now - ultimo) * 1000.0 / Stopwatch.Frequency;
                if (gap > maxGap) maxGap = gap;
                ultimo = now;
            };
            latido.Start();

            lista = NewSideList(string.Empty);
            lista.Destination = destino;
            SwitchToList(lista);

            // 1) Añadir la carpeta por el camino normal.
            maxGap = 0; ultimo = Stopwatch.GetTimestamp(); sw.Restart();
            await AddPathsAsync(new[] { carpeta }, lista, askDestination: false);
            var gap1 = maxGap;
            report.Add("anadir_ms=" + sw.ElapsedMilliseconds + ",latido_max_ms=" + Math.Round(gap1) + ",items=" + lista.Items.Count);

            // 2) Rutinas del tic con la lista llena (sin copia). Cada una se mide por separado.
            void Medir(string nombre, Action accion)
            {
                var t = Stopwatch.StartNew();
                accion();
                report.Add(nombre + "_ms=" + t.ElapsedMilliseconds);
            }
            Medir("reconstruir", () => RebuildRows());
            Medir("pie", () => UpdateFooter());
            Medir("trabajos", () => UpdateJobs());
            Medir("botones", () => UpdateButtons());
            Medir("columnas", () => ResizeColumns());
            Medir("tic", () => TimerTick());

            // 3) Volver a añadir la misma carpeta (captura 113).
            maxGap = 0; ultimo = Stopwatch.GetTimestamp(); sw.Restart();
            await AddPathsAsync(new[] { carpeta }, lista, askDestination: false);
            var gap2 = maxGap;
            report.Add("reanadir_ms=" + sw.ElapsedMilliseconds + ",latido_max_ms=" + Math.Round(gap2) + ",items=" + lista.Items.Count);

            if (gap1 >= 5000 || gap2 >= 5000)
            {
                report.Add("error=la ventana se quedó sin responder más de 5 s (" + Math.Round(Math.Max(gap1, gap2)) + " ms)");
                ok = false;
            }
        }
        catch (Exception ex)
        {
            report.Add("excepcion=" + ex.GetType().Name + ": " + ex.Message);
            ok = false;
        }
        finally
        {
            try { latido?.Stop(); latido?.Dispose(); } catch { }
            try
            {
                if (lista is not null && _lists.Contains(lista)) DeleteList(lista, ask: false);
                if (listaAntes is not null && _lists.Contains(listaAntes)) SwitchToList(listaAntes);
            }
            catch { }
            try
            {
                await Task.Run(() =>
                {
                    if (Directory.Exists(carpeta)) Directory.Delete(carpeta, recursive: true);
                });
            }
            catch { }
        }

        report.Add("resultado=" + (ok ? "OK" : "FALLO"));
        try { File.WriteAllLines(reportPath, report); } catch { }
        return ok;
    }
}
