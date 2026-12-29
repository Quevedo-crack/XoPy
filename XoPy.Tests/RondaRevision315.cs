using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// RONDA 3.1.5.
/// (a) Orden: cada cabecera tiene TRES estados (ascendente, descendente, orden inicial por Llegada) y
///     todas las ordenaciones tienen desempate final por Id.
/// (b) Cerrar: con varias listas marcadas en TRABAJOS, el botón, Supr, Mayús+Supr y el menú cierran TODAS.
/// (c) Lista en pausa: «Saltar» en pausa deja el archivo abierto a la vista con «Saltando…».
/// </summary>
public sealed class RondaRevision315
{
    private static string Codigo(string nombre)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "XoPy"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "XoPy", nombre)).Replace("\r\n", "\n");
    }

    private static string Bloque(string codigo, string desde, string hasta)
    {
        var inicio = codigo.IndexOf(desde, StringComparison.Ordinal);
        Assert.True(inicio >= 0, "No se encuentra: " + desde);
        var fin = codigo.IndexOf(hasta, inicio + desde.Length, StringComparison.Ordinal);
        Assert.True(fin > inicio, "No se encuentra el final: " + hasta);
        return codigo.Substring(inicio, fin - inicio);
    }

    // ── (c) «Saltando…» ─────────────────────────────────────────────────────────────

    [Fact]
    public void Saltando_SeMuestraMientrasElArchivoAbiertoSeSuelta_EnPausa()
    {
        var item = new TransferItem { State = ItemState.Paused, SaltoPedido = true };
        Assert.Equal("Saltando…", item.StateText);
    }

    [Fact]
    public void Saltando_TambienCuandoCopiaSinPausa()
    {
        var item = new TransferItem { State = ItemState.Running, SaltoPedido = true };
        Assert.Equal("Saltando…", item.StateText);
    }

    [Fact]
    public void Saltando_NoSeMuestraSinPedirlo()
    {
        var item = new TransferItem { State = ItemState.Paused };
        Assert.Equal("En pausa", item.StateText);
        var pendiente = new TransferItem { State = ItemState.Pending, SaltoPedido = true };
        Assert.Equal("En cola", pendiente.StateText);
    }

    [Fact]
    public void Saltando_NoSeGuardaEnElHistorial()
    {
        // Es un indicador de la interfaz: no debe escribirse en el JSON de las listas guardadas.
        var item = new TransferItem { Name = "x", SourcePath = @"C:\o\x", DestinationPath = @"D:\x", SaltoPedido = true };
        var json = System.Text.Json.JsonSerializer.Serialize(HistoryRestore.ToHistoryItem(item));
        Assert.DoesNotContain("SaltoPedido", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Saltar_EnElMotor_MarcaElArchivoAbiertoParaQueSeVea()
    {
        var motor = Codigo("CopyEngine.cs");
        // 3.1.9: SkipCurrent(objetivo) delega el marcado en MarcarParaSaltar.
        var cuerpo = Bloque(motor, "private bool MarcarParaSaltar(", "private bool MarcarPendienteParaSaltar(");
        Assert.Contains("item.SaltoPedido = true;", cuerpo);
        // El indicador se apaga al terminar el intento, también en el camino de salto.
        var proceso = Bloque(motor, "private async Task ProcessItemAsync(", "private async Task ProcessAsync(");
        Assert.Contains("item.SaltoPedido = false;", proceso);
    }

    // ── (a) Orden en tres estados ──────────────────────────────────────────────────

    [Fact]
    public void Orden_CabeceraTerceraPulsacionVuelveAlOrdenInicial()
    {
        var clic = Bloque(Codigo("MainForm.Queue.cs"), "private void ListColumnClick(", "private static string TypeKey(");
        // Descendente ya puesto → el siguiente clic devuelve el orden inicial por llegada.
        Assert.Contains("if (_lastSortField == field && _lastSortInverted)", clic);
        Assert.Contains("SortQueue(QueueSortField.Arrival);", clic);
    }

    [Fact]
    public void Orden_DesempateFinalPorIdEnTodasLasOrdenaciones()
    {
        // Comportamiento (3.2.0): para cada criterio el resultado es el mismo sin importar la posición de entrada.
        // Es lo que garantiza el desempate final; antes se comprobaba buscando texto en el código fuente.
        var campos = Enum.GetValues<CampoOrden>();
        foreach (var campo in campos)
        {
            foreach (var invertir in new[] { false, true })
            {
                var items = Enumerable.Range(0, 6).Select(i => new TransferItem
                {
                    Kind = ItemKind.File,
                    SourcePath = $"C:\\origen\\f{i % 3}.bin",
                    RelativePath = $"f{i % 3}.bin",
                    SizeBytes = 10 * (i % 2),
                    State = ItemState.Pending,
                }).ToList();
                var directo = XoPy.OrdenCola.Ordenar(items, campo, invertir, _ => DateTime.MinValue);
                var invertida = XoPy.OrdenCola.Ordenar(items.AsEnumerable().Reverse().ToList(), campo, invertir, _ => DateTime.MinValue);
                Assert.Equal(directo.Select(item => item.Id), invertida.Select(item => item.Id));
            }
        }
    }

    [Fact]
    public void Orden_ElMenuDiceOrdenInicial()
    {
        var menu = Codigo("MainForm.cs");
        Assert.Contains("Add(\"Orden inicial\", () => SortQueue(QueueSortField.Arrival));", menu);
    }

    [Fact]
    public void Orden_InicialEsElLlegadaQueSobreviveAOrdenar()
    {
        // Mismo criterio que usa SortQueue: el orden inicial es el número de llegada, no la posición actual.
        var a = new TransferItem { Name = "a" };
        var b = new TransferItem { Name = "b" };
        var c = new TransferItem { Name = "c" };
        var lista = new List<TransferItem> { c, a, b };
        lista.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.Ordinal));
        var inicial = lista.OrderBy(item => item.Llegada).ThenBy(item => item.Id).Select(item => item.Name).ToList();
        Assert.Equal(new[] { "a", "b", "c" }, inicial);
    }

    // ── (b) Cerrar varias listas ───────────────────────────────────────────────────

    [Fact]
    public void CerrarConShift_BotonCierraTodasLasMarcadas()
    {
        var codigo = Codigo("MainForm.cs");
        var boton = Bloque(codigo, "closeListButton.Click += (_, _) =>", "// ═══ GUARDAR Y ABRIR LISTAS");
        Assert.Contains("SelectedJobLists()", boton);
        Assert.Contains("DeleteLists(marcadas, ask: ModifierKeys != Keys.Shift)", boton);
    }

    [Fact]
    public void CerrarConShift_TeclaYMenuPasanPorLaMismaRuta()
    {
        var codigo = Codigo("MainForm.cs");
        var ruta = Bloque(codigo, "private void CloseMarkedJobLists(bool ask)", "private List<TransferList> SelectedJobLists()");
        Assert.Contains("DeleteLists(marcadas, ask)", ruta);
        Assert.Contains("DeleteList(SelectedJobList(), ask)", ruta);
        Assert.Contains("CloseMarkedJobLists(ask: false)", codigo);
        Assert.Contains("CloseMarkedJobLists(ask: !e.Shift)", codigo);
    }
}
