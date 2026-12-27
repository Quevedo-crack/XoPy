#if XOPY_AUTOPRUEBAS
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

            // 3) Volver a añadir la misma carpeta, en reposo (captura 113 sin copia).
            maxGap = 0; ultimo = Stopwatch.GetTimestamp(); sw.Restart();
            await AddPathsAsync(new[] { carpeta }, lista, askDestination: false);
            var gap2 = maxGap;
            report.Add("reanadir_ms=" + sw.ElapsedMilliseconds + ",latido_max_ms=" + Math.Round(gap2) + ",items=" + lista.Items.Count);

            // 4) Copia en marcha con la lista llena: volver a añadir mientras copia y después con la copia en pausa
            //    (es el estado de las capturas 110–113). El latido mide el bloqueo durante todo el tramo.
            double gap3 = 0, gap4 = 0;
            await StartTransferAsync(OperationType.Copy);
            var espera = Stopwatch.StartNew();
            while (!AnyEngineRunning && espera.ElapsedMilliseconds < 20000) await Task.Delay(20);
            report.Add("copia_arranca=" + AnyEngineRunning + ",ms=" + espera.ElapsedMilliseconds);
            if (AnyEngineRunning)
            {
                Medir("tic_copiando", () => TimerTick());
                await Task.Delay(400);
                maxGap = 0; ultimo = Stopwatch.GetTimestamp(); sw.Restart();
                await AddPathsAsync(new[] { carpeta }, lista, askDestination: false);
                gap3 = maxGap;
                report.Add("reanadir_copiando_ms=" + sw.ElapsedMilliseconds + ",latido_max_ms=" + Math.Round(gap3) + ",items=" + lista.Items.Count);

                EngineOf(lista).SetPaused(true);
                await Task.Delay(400);
                maxGap = 0; ultimo = Stopwatch.GetTimestamp(); sw.Restart();
                await AddPathsAsync(new[] { carpeta }, lista, askDestination: false);
                gap4 = maxGap;
                report.Add("reanadir_en_pausa_ms=" + sw.ElapsedMilliseconds + ",latido_max_ms=" + Math.Round(gap4) + ",items=" + lista.Items.Count);
                Medir("tic_en_pausa", () => TimerTick());
                EngineOf(lista).SetPaused(false);
            }

            // Espera a que acabe la copia (la ventana sigue viva mientras tanto: el latido lo mide).
            espera.Restart();
            maxGap = 0; ultimo = Stopwatch.GetTimestamp();
            var maxFin = 0.0;
            while (AnyEngineRunning && espera.ElapsedMilliseconds < 300000)
            {
                await Task.Delay(100);
                if (maxGap > maxFin) maxFin = maxGap;
                maxGap = 0; ultimo = Stopwatch.GetTimestamp();
            }
            report.Add("copia_fin_ms=" + espera.ElapsedMilliseconds + ",latido_max_durante_copia_ms=" + Math.Round(maxFin)
                + ",copiados=" + lista.Items.Count(i => i.State == ItemState.Completed));

            // 5) Copiar OTRA VEZ la carpeta ya copiada (60.000 archivos completados): la preparación mira el disco
            //    de cada archivo. Mide cuánto tarda y cuánto bloquea la ventana.
            maxGap = 0; ultimo = Stopwatch.GetTimestamp(); sw.Restart();
            await StartTransferAsync(OperationType.Copy);
            espera.Restart();
            while (AnyEngineRunning && espera.ElapsedMilliseconds < 300000) await Task.Delay(50);
            await Task.Delay(300);
            var gap5 = maxGap;
            report.Add("recopiar_ms=" + sw.ElapsedMilliseconds + ",latido_max_ms=" + Math.Round(gap5)
                + ",copiados=" + lista.Items.Count(i => i.State == ItemState.Completed));

            if (gap1 >= 5000 || gap2 >= 5000 || gap3 >= 5000 || gap4 >= 5000 || maxFin >= 5000 || gap5 >= 5000)
            {
                report.Add("error=la ventana se quedó sin responder más de 5 s (" + Math.Round(new[] { gap1, gap2, gap3, gap4, maxFin, gap5 }.Max()) + " ms)");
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
            try { latido?.Stop(); latido?.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            try
            {
                if (lista is not null && _lists.Contains(lista)) DeleteList(lista, ask: false);
                if (listaAntes is not null && _lists.Contains(listaAntes)) SwitchToList(listaAntes);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            try
            {
                await Task.Run(() =>
                {
                    if (Directory.Exists(carpeta)) Directory.Delete(carpeta, recursive: true);
                    if (Directory.Exists(destino)) Directory.Delete(destino, recursive: true);
                });
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        report.Add("resultado=" + (ok ? "OK" : "FALLO"));
        try { File.WriteAllLines(reportPath, report); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return ok;
    }
}
#endif // XOPY_AUTOPRUEBAS
