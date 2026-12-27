#if XOPY_AUTOPRUEBAS
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace XoPy;

public sealed partial class MainForm
{
    /// <summary>
    /// Autoprueba de la 2.8.8.x (captura 110–113):
    /// (1) subir un archivo sobre una cabecera «(continuación)» plegada lo deja justo encima de ESA cabecera,
    ///     no encima de la carpeta original;
    /// (2) «Cancelar» en el aviso de espacio marca la lista como cancelada y no vuelve a preguntar solo;
    /// (3) el destino de cada fila sale con el índice por id en tiempo acotado (no O(n) por nivel).
    /// </summary>
    private bool RunContinuacionSelfTest(string reportPath)
    {
        var report = new List<string>();
        var ok = true;

        void Check(bool condition, string error)
        {
            if (condition) return;
            report.Add("error=" + error);
            ok = false;
        }

        var listaAntes = _activeList;
        TransferList? lista = null;
        try
        {
            lista = NewSideList(string.Empty);
            SwitchToList(lista);

            // ── (1) Reordenación sobre «(continuación)» plegada ──
            var carpeta = new TransferItem
            {
                Kind = ItemKind.Folder,
                Name = "F",
                RelativePath = "F",
                SourcePath = "C:\\prueba\\F",
                IsExpanded = true
            };
            lista.Items.Add(carpeta);
            var hijos = new List<TransferItem>();
            for (var a = 0; a < 10; a++)
            {
                var archivo = new TransferItem
                {
                    Kind = ItemKind.File,
                    ParentId = carpeta.Id,
                    Name = "f" + a + ".bin",
                    RelativePath = "F\\f" + a + ".bin",
                    SourcePath = "C:\\prueba\\F\\f" + a + ".bin",
                    SizeBytes = 1024,
                    Depth = 1
                };
                hijos.Add(archivo);
                lista.Items.Add(archivo);
            }
            var medio = new TransferItem
            {
                Kind = ItemKind.File, Name = "medio.bin", RelativePath = "medio.bin",
                SourcePath = "C:\\prueba\\medio.bin", SizeBytes = 1024, Depth = 0
            };
            var suelto = new TransferItem
            {
                Kind = ItemKind.File, Name = "suelto.bin", RelativePath = "suelto.bin",
                SourcePath = "C:\\prueba\\suelto.bin", SizeBytes = 1024, Depth = 0
            };
            lista.Items.Add(medio);
            lista.Items.Add(suelto);

            // Orden visual: carpeta(f0..f4) | medio | carpeta(f5..f9) | suelto. El archivo «medio» separa
            // los dos tramos de la carpeta; el segundo («(continuación)») queda plegado. Subir «suelto»
            // sobre ese tramo plegado debe dejarlo justo ENCIMA de él (entre «medio» y f5), no encima de f0.
            lista.VisualOrder.Clear();
            lista.VisualOrder.Add(carpeta.Id);
            lista.VisualOrder.AddRange(hijos.Take(5).Select(i => i.Id));
            lista.VisualOrder.Add(medio.Id);
            lista.VisualOrder.AddRange(hijos.Skip(5).Select(i => i.Id));
            lista.VisualOrder.Add(suelto.Id);

            RebuildRows();
            _blockState[BlockKey(carpeta, 0)] = true;
            _blockState[BlockKey(carpeta, 1)] = false; // el segundo tramo, plegado
            RebuildRows();

            // Subir «suelto» sobre el tramo plegado: debe quedar justo antes de f5 (encima de la cabecera
            // «(continuación)»), es decir, detrás de «medio». Antes se anclaba a f0 y saltaba encima de la carpeta.
            var movido = MoveBlock(suelto, -1);
            RebuildRows();
            var pos = new Dictionary<Guid, int>();
            for (var i = 0; i < _visualOrder.Count; i++) pos[_visualOrder[i]] = i;
            Check(movido, "el archivo no se movió al subir");
            Check(pos[suelto.Id] == pos[hijos[5].Id] - 1,
                "subir sobre «(continuación)» no dejó el archivo justo encima del tramo plegado");
            Check(pos[suelto.Id] > pos[medio.Id], "el archivo se colocó por encima de «medio» (saltó de sitio)");
            Check(pos[suelto.Id] > pos[hijos[0].Id], "el archivo se colocó encima de la carpeta original");

            var plan = BuildRowPlan();
            var cabecera = plan.FindIndex(row => row.Header && row.Key == BlockKey(carpeta, 1));
            report.Add("tramo2_visible=" + (cabecera >= 0));
            Check(cabecera > 0 && plan[cabecera - 1].Item.Id == suelto.Id,
                "la fila anterior a «(continuación)» no es el archivo movido");

            // ── (2) «Cancelar» en el aviso de espacio ──
            var prompts = _freeSpacePromptCount;
            _freeSpaceDecisionForTest = (root, needed, available) => 2;
            _freeSpaceAvailableForTest = 0;
            // Una unidad que EXISTE en el runner (si no, XoPy copia sin preguntar y la prueba no dice nada).
            var unidad = Path.GetPathRoot(Path.GetTempPath()) ?? "C:\\";
            bool cabe;
            try
            {
                cabe = ConfirmFreeSpace(unidad, 1024, lista, out _, out _);
            }
            finally
            {
                _freeSpaceDecisionForTest = null;
                _freeSpaceAvailableForTest = null;
            }
            Check(!cabe, "«Cancelar» no detuvo la copia");
            Check(_freeSpacePromptCount == prompts + 1, "«Cancelar» no llegó a preguntar una vez");
            Check(_spaceCancelledLists.Contains(lista.Id), "la lista cancelada no quedó marcada");
            Check(!lista.Queued, "la lista cancelada quedó en cola");
            report.Add("cancelar_marcada=" + _spaceCancelledLists.Contains(lista.Id));

            // ── (3) Destino por índice: tiempo acotado con una lista grande ──
            var grande = NewSideList(string.Empty);
            SwitchToList(grande);
            var raiz = new TransferItem { Kind = ItemKind.Folder, Name = "R", RelativePath = "R", SourcePath = "C:\\R", DestinationRoot = "D:\\Destino" };
            grande.Items.Add(raiz);
            var padre = raiz;
            for (var nivel = 0; nivel < 20; nivel++)
            {
                var sub = new TransferItem { Kind = ItemKind.Folder, Name = "N" + nivel, ParentId = padre.Id, RelativePath = padre.RelativePath + "\\N" + nivel, SourcePath = "C:\\R\\N" + nivel, Depth = nivel + 1 };
                grande.Items.Add(sub);
                padre = sub;
            }
            for (var a = 0; a < 20000; a++)
            {
                grande.Items.Add(new TransferItem { Kind = ItemKind.File, ParentId = padre.Id, Name = "a" + a, RelativePath = "x", SourcePath = "C:\\R\\a" + a, SizeBytes = 1, Depth = 21 });
            }
            var index = BuildItemIndex(grande.Items);
            var sw = Stopwatch.StartNew();
            var sinRaiz = 0;
            foreach (var item in grande.Items.Where(i => i.Kind == ItemKind.File))
            {
                if (OwnRootWith(item, index) is null) sinRaiz++;
            }
            var ms = sw.ElapsedMilliseconds;
            report.Add("destino_20000_ms=" + ms + ",sin_raiz=" + sinRaiz);
            Check(sinRaiz == 0, "algún archivo profundo perdió su destino propio");
            Check(ms < 3000, "resolver el destino de 20.000 archivos tardó demasiado (" + ms + " ms)");
        }
        catch (Exception ex)
        {
            report.Add("excepcion=" + ex.GetType().Name + ": " + ex.Message);
            ok = false;
        }
        finally
        {
            try
            {
                _freeSpaceDecisionForTest = null;
                _freeSpaceAvailableForTest = null;
                if (lista is not null && _lists.Contains(lista)) DeleteList(lista, ask: false);
                if (listaAntes is not null && _lists.Contains(listaAntes)) SwitchToList(listaAntes);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        report.Add("resultado=" + (ok ? "OK" : "FALLO"));
        try { File.WriteAllLines(reportPath, report); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return ok;
    }
}
#endif // XOPY_AUTOPRUEBAS
