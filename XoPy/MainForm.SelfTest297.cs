using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace XoPy;

public sealed partial class MainForm
{
    /// <summary>
    /// Autoprueba de la 2.8.7: (1) aviso de espacio al añadir, también a una lista nueva;
    /// (2) la cabecera sigue al archivo que el motor copia; (3) con la copia en pausa no se
    /// despacha nada nuevo y reordenar pone el archivo elegido el primero de lo que falta.
    /// </summary>
    private void RunPrueba297(string folder, List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(folder, "prueba297");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var origen = Path.Combine(raiz, "origen");
        var destino = Path.Combine(raiz, "destino");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(destino);

        // Un archivo de 200 MB primero (su copia dura lo bastante para mirar la cabecera y pausar a
        // mitad), y sesenta de 2 MB detrás para que haya cola pendiente que reordenar.
        var primero = Path.Combine(origen, "a000.bin");
        using (var fs = new FileStream(primero, FileMode.Create, FileAccess.Write)) fs.SetLength(200L * 1024 * 1024);
        var resto = new List<string>();
        for (var n = 0; n < 60; n++)
        {
            var ruta = Path.Combine(origen, $"b{n:000}.bin");
            File.WriteAllBytes(ruta, new byte[2 * 1024 * 1024]);
            resto.Add(ruta);
        }
        var pequeno = Path.Combine(origen, "pequeno.bin");
        File.WriteAllBytes(pequeno, new byte[4096]);

        void Pausa(int ms)
        {
            var hasta = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < hasta) { Application.DoEvents(); Thread.Sleep(10); }
        }

        try
        {
            EnsureDefaultList();
            WaitForEngineIdle(120000);
            AddNewList(destino);
            _destination.Text = destino;
            var lista = _activeList!;
            var engine = EngineOf(lista);

            // 1) AVISO DE ESPACIO. Un archivo pequeño no avisa; uno que no cabe, sí (y también en una
            // lista que acaba de crearse). El archivo ficticio se quita antes de copiar nada.
            var antes = new HashSet<Guid>(_lists.SelectMany(l => l.Items).Select(i => i.Id));
            WaitForQueueTask(AddPathsAsync(new[] { pequeno }, lista, askDestination: false));
            var avisosPequeno = AvisosDeEspacio(antes).Count;
            report.Add($"prueba297_aviso_pequeno={avisosPequeno}");
            Check(avisosPequeno == 0, "avisa de espacio al añadir un archivo de 4 KB");

            var antesGrande = new HashSet<Guid>(_lists.SelectMany(l => l.Items).Select(i => i.Id));
            var grande = new TransferItem
            {
                Kind = ItemKind.File,
                SourcePath = Path.Combine(origen, "gigante.bin"),
                SizeBytes = long.MaxValue / 4,
                State = ItemState.Pending,
            };
            lista.Items.Add(grande);
            var avisosGrande = AvisosDeEspacio(antesGrande);
            lista.Items.Remove(grande);
            report.Add($"prueba297_aviso_grande={avisosGrande.Count}");
            Check(avisosGrande.Count >= 1, "no avisa de espacio al añadir algo que no cabe");

            // 2) COLA REAL: archivo grande + sesenta medianos; arranca la copia.
            WaitForQueueTask(AddPathsAsync(new[] { primero }, lista, askDestination: false));
            WaitForQueueTask(AddPathsAsync(resto, lista, askDestination: false));
            StartTransfer(OperationType.Copy);
            Check(EsperarHasta(() => engine.IsRunning, 15000), "la copia no arrancó");

            // La cabecera debe encontrar el archivo en curso (antes decía «Preparando…»).
            TransferItem? curso = null;
            var limite = Environment.TickCount64 + 10000;
            while (curso is null && Environment.TickCount64 < limite && engine.IsRunning)
            {
                curso = engine.ItemInProgress();
                Pausa(20);
            }
            report.Add($"prueba297_cabecera_en_curso={(curso is null ? "ninguno" : Path.GetFileName(curso.SourcePath))}");
            Check(curso is not null, "con la copia en marcha la cabecera no encuentra ningún archivo en curso");

            // 3) PAUSA. Con la copia parada no entra nada nuevo en la cola; lo pendiente se puede reordenar.
            engine.SetPaused(true);
            Check(EsperarHasta(() => engine.IsPaused, 5000), "no se pudo pausar la copia");
            Pausa(300);
            var pendientesAntes = engine.PendingSnapshot().Count;
            Pausa(1200);
            var pendientesDespues = engine.PendingSnapshot().Count;
            report.Add($"prueba297_pausa_cola={pendientesAntes}->{pendientesDespues}");
            Check(pendientesAntes == pendientesDespues, "con la copia en pausa el motor siguió tomando archivos nuevos");

            var visual = InVisualOrder(
                lista.Items.Where(i => i.Kind == ItemKind.File && i.State == ItemState.Pending), lista);
            var primeroVisual = visual.FirstOrDefault();
            var primeroMotor = engine.PendingSnapshot().FirstOrDefault(i => i.State == ItemState.Pending);
            Check(primeroVisual is not null, "no quedan pendientes en pausa para la prueba de orden");
            Check(primeroVisual is null || primeroMotor?.Id == primeroVisual.Id,
                $"con la copia en pausa, el primero de la lista ({Path.GetFileName(primeroVisual?.SourcePath ?? "-")}) " +
                $"no es el primero que copiará el motor ({Path.GetFileName(primeroMotor?.SourcePath ?? "-")})");

            if (visual.Count > 1)
            {
                var elegido = visual[visual.Count - 1];
                var orden = new List<TransferItem> { elegido };
                orden.AddRange(visual.Where(i => i.Id != elegido.Id));
                engine.Reorder(orden);
                var nuevoPrimero = engine.PendingSnapshot().FirstOrDefault(i => i.State == ItemState.Pending);
                report.Add($"prueba297_orden_en_pausa={Path.GetFileName(nuevoPrimero?.SourcePath ?? "-")}");
                Check(nuevoPrimero?.Id == elegido.Id, "reordenar con la copia en pausa no puso el archivo elegido el primero");
            }

            // 4) REANUDAR: todo se copia y el destino recibe los 62 archivos (grande, pequeño y 60 medianos).
            engine.SetPaused(false);
            WaitForEngineIdle(120000);
            var copiados = Directory.Exists(destino) ? Directory.GetFiles(destino).Length : -1;
            report.Add($"prueba297_copiados={copiados}");
            Check(copiados == 62, $"al reanudar se copiaron {copiados} de 62 archivos");
        }
        finally
        {
            try { if (_activeList is not null) EngineOf(_activeList).SetPaused(false); } catch { }
        }
    }
}
