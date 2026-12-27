#if XOPY_AUTOPRUEBAS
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
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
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
            // 60 s y no 15: en un runner lento la preparación puede tardar más, y la copia arranca
            // después. Si aun así no arranca, el informe dice en qué estado quedó el motor.
            // La copia arranca EN PAUSA (ver HoldOnNextStart): en este equipo la copia de 320 MB dura
            // 0,1 s y terminaba antes de que la prueba pudiera pausarla.
            engine.HoldOnNextStart();
            StartTransfer(OperationType.Copy);
            var arrancoAVarios = EsperarHasta(() => engine.IsRunning, 60000);
            if (!arrancoAVarios)
                report.Add($"prueba297_no_arranco=estado:{_currentStatus},pendientes_scan={_pendingScans.Count},motor_pendientes={engine.PendingSnapshot().Count}");
            Check(arrancoAVarios, "la copia no arrancó");
            // PAUSA AL ARRANCAR. Con la copia libre, un runner rápido terminaba los 320 MB antes de
            // pausar (y la prueba de orden se quedaba sin pendientes). Pausada, lo que ya se copia
            // sigue su camino y lo demás espera: el orden y la cola se miden siempre igual.
            engine.SetPaused(true);
            Check(EsperarHasta(() => engine.IsPaused, 5000), "no se pudo pausar la copia");

            // La cabecera debe mostrar un ARCHIVO (antes decía «Preparando…»). Con la copia recién
            // arrancada en pausa todavía no hay ninguno abierto: sale el siguiente pendiente.
            UpdateFooter();
            Pausa(50);
            var cabecera = _hdrTargetPath.Text ?? string.Empty;
            report.Add($"prueba297_cabecera_en_curso={cabecera}");
            Check(cabecera.Length > 0 && cabecera != "—" && !cabecera.StartsWith("Preparando", StringComparison.Ordinal),
                  "con la copia en marcha la cabecera no muestra ningún archivo");

            // 3) Con la copia parada no entra nada nuevo en la cola; lo pendiente se puede reordenar.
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
            try { if (_activeList is not null) EngineOf(_activeList).SetPaused(false); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
    }

    /// <summary>
    /// Prueba de la 2.8.7 con la lista DESPLEGADA (carpeta expandida, como en el caso del usuario):
    /// subir y bajar un archivo con los botones no debe llevar la lista al principio ni al final, y
    /// el archivo movido debe quedar visible.
    /// </summary>
    private void RunScrollCarpeta297(string folder, List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(folder, "scroll297");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        var origen = Path.Combine(raiz, "carpeta");
        Directory.CreateDirectory(origen);
        for (var n = 1; n <= 80; n++) File.WriteAllBytes(Path.Combine(origen, $"s{n:00}.bin"), new byte[1024]);

        void Pausa(int ms)
        {
            var hasta = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < hasta) { Application.DoEvents(); Thread.Sleep(10); }
        }
        int FilaDe(Guid id) => _plan.FindIndex(entry => entry.Item.Id == id);

        var lista = (TransferList?)null;
        try
        {
            AddNewList(Path.Combine(raiz, "destino"));
            lista = _activeList;
            WaitForQueueTask(AddPathsAsync(new[] { origen }, askDestination: false));
            Pausa(200);
            ExpandAll(true);
            RebuildRows();
            Pausa(200);
            Check(_list.Items.Count > 40, $"la lista desplegada tiene solo {_list.Items.Count} filas para la prueba");

            ScrollToRow(30);
            Pausa(150);
            var arriba = CurrentTopIndex();
            // Un archivo (no carpeta) que se vea unas filas más abajo de la parte superior.
            var fila = -1;
            for (var index = arriba + 3; index < _list.Items.Count; index++)
            {
                if (_list.Items[index].Tag is TransferItem t && t.Kind == ItemKind.File) { fila = index; break; }
            }
            Check(fila >= 0, "no hay un archivo visible para mover");
            if (fila < 0) return;
            var id = ((TransferItem)_list.Items[fila].Tag!).Id;
            _list.SelectedIndices.Clear();
            SelectRow(_list.Items[fila]);

            // Subir y bajar varias veces: la posición de la lista no cambia y el archivo queda a la vista.
            var pasos = new[] { -1, -1, 1, 1, 1, -1 };
            foreach (var paso in pasos)
            {
                MoveSelected(paso);
                Pausa(200);
                var top = CurrentTopIndex();
                var at = FilaDe(id);
                var rowH = Math.Max(1, _list.Items[Math.Clamp(top, 0, _list.Items.Count - 1)].Bounds.Height);
                var visibles = Math.Max(1, _list.ClientSize.Height / rowH - 1);
                report.Add($"scroll_carpeta297_paso={paso}:top={arriba}->{top},fila={at},visibles={visibles}");
                Check(top == arriba,
                    $"mover {(paso < 0 ? "hacia arriba" : "hacia abajo")} llevó la lista de la fila {arriba} a la {top}");
                Check(at >= top && at < top + visibles,
                    $"el archivo movido quedó fuera de la vista (fila {at}, vista desde {top})");
            }
        }
        finally
        {
            if (lista is not null && _lists.Contains(lista)) DeleteLists(new List<TransferList> { lista }, ask: false);
        }
    }
}
#endif // XOPY_AUTOPRUEBAS
