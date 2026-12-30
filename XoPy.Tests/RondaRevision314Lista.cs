using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.4, punto 1 (lista en pausa): «Saltar» en pausa mantiene a la vista el archivo que estaba abierto.
/// Punto 2 (orden): el orden inicial de la lista se guarda al crear cada elemento y es el desempate de
/// cualquier ordenación, de modo que volver al «Orden inicial de la lista» lo restaura.
/// </summary>
public sealed class RondaRevision314Lista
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
        var fin = codigo.IndexOf(hasta, inicio, StringComparison.Ordinal);
        Assert.True(fin > inicio, "No se encuentra el final: " + hasta);
        return codigo.Substring(inicio, fin - inicio);
    }

    [Fact]
    public void Llegada_CreceEnElOrdenEnQueSeCrean()
    {
        var primero = new TransferItem();
        var segundo = new TransferItem();
        var tercero = new TransferItem();
        Assert.True(primero.Llegada < segundo.Llegada);
        Assert.True(segundo.Llegada < tercero.Llegada);
    }

    [Fact]
    public void Llegada_NoCambiaAlReordenarLaLista()
    {
        var a = new TransferItem { Name = "a" };
        var b = new TransferItem { Name = "b" };
        var lista = new List<TransferItem> { b, a };
        // Ordenar por nombre o por destino reescribe la lista; el número de llegada no cambia.
        var llegadaA = a.Llegada;
        lista.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.Ordinal));
        Assert.Equal(llegadaA, a.Llegada);
        Assert.Equal(new[] { a, b }, lista);
        var inicial = lista.OrderBy(item => item.Llegada).ToList();
        Assert.Equal(new[] { a, b }, inicial);
    }

    [Fact]
    public void OrdenInicial_SeRestauraDespuesDeOrdenarPorDestino()
    {
        var primero = new TransferItem { Name = "1", DestinationPath = @"D:\z" };
        var segundo = new TransferItem { Name = "2", DestinationPath = @"D:\a" };
        var tercero = new TransferItem { Name = "3", DestinationPath = @"D:\m" };
        var original = new List<TransferItem> { primero, segundo, tercero };

        // Ordenar por destino (como hace SortQueue con su comparador) cambia el orden de la lista…
        var porDestino = original.OrderBy(item => item.DestinationPath, StringComparer.OrdinalIgnoreCase).ToList();
        Assert.Equal(new[] { segundo, tercero, primero }, porDestino);

        // …y el «Orden inicial» lo devuelve al que tenía al añadirse, aunque la lista ya no esté en ese orden.
        var restaurada = porDestino.OrderBy(item => item.Llegada).ToList();
        Assert.Equal(new[] { primero, segundo, tercero }, restaurada);
    }

    [Fact]
    public void FilaAVer_EnPausaConservaElArchivoEnCurso()
    {
        // Fila 0: pendiente; fila 1: el archivo abierto (pausado); fila 2: pendiente.
        var filas = new (ItemKind Kind, ItemState State)?[]
        {
            (ItemKind.File, ItemState.Pending),
            (ItemKind.File, ItemState.Paused),
            (ItemKind.File, ItemState.Pending),
        };
        Assert.Equal(1, MainForm.PrimeraFilaAVer(filas));
    }

    [Fact]
    public void FilaAVer_SinArchivoEnCursoVaAlPrimerPendiente()
    {
        var filas = new (ItemKind Kind, ItemState State)?[]
        {
            (ItemKind.Folder, ItemState.Pending),
            (ItemKind.File, ItemState.Completed),
            (ItemKind.File, ItemState.Pending),
            (ItemKind.File, ItemState.Pending),
        };
        Assert.Equal(2, MainForm.PrimeraFilaAVer(filas));
    }

    [Fact]
    public void FilaAVer_IgnoraFilasSinDatosYSinPendientes()
    {
        var filas = new (ItemKind Kind, ItemState State)?[]
        {
            null,
            (ItemKind.File, ItemState.Completed),
        };
        Assert.Equal(-1, MainForm.PrimeraFilaAVer(filas));
    }

    [Fact]
    public void Saltar_AlineaLaListaConLaFilaDelArchivoEnCurso()
    {
        var alinear = Bloque(Codigo("MainForm.Queue.cs"), "private void AlignToNextPending()", "/// <summary>\n    /// Listas que ha parado");
        Assert.Contains("PrimeraFilaAVer(", alinear);
        Assert.Contains("EnsureVisible(indice)", alinear);
    }

    [Fact]
    public void Ordenar_LosEmpatesVuelvenAlOrdenInicialYNoAlAnterior()
    {
        // Comportamiento (3.2.0): dos elementos con el mismo tamaño salen en orden de llegada, aunque la lista
        // de entrada venga al revés (es decir, en la posición que tuvieran tras una ordenación anterior).
        var primero = new TransferItem { Kind = ItemKind.File, SourcePath = "C:\\o\\igual-1.bin", SizeBytes = 5, State = ItemState.Pending };
        var segundo = new TransferItem { Kind = ItemKind.File, SourcePath = "C:\\o\\igual-2.bin", SizeBytes = 5, State = ItemState.Pending };
        var ordenado = XoPy.OrdenCola.Ordenar(new[] { segundo, primero }, XoPy.CampoOrden.Tamano, false, _ => DateTime.MinValue);
        Assert.Equal(new[] { primero.Id, segundo.Id }, ordenado.Select(item => item.Id));
    }

    [Fact]
    public void Menu_OfreceElOrdenInicialDeLaLista()
    {
        var menu = Codigo("MainForm.cs");
        Assert.Contains("SortQueue(QueueSortField.Arrival)", menu);
    }

    [Fact]
    public void OrdenInicial_SobreviveAGuardarYCargarLaLista()
    {
        // 3.1.4: el orden inicial se guardaba como el orden VISUAL (ya ordenado) y al cargar se renumeraba:
        // «Orden inicial» dejaba de devolver el orden original en listas guardadas.
        var primero = new TransferItem { Name = "1", SourcePath = @"C:\o\1", DestinationPath = @"D:\z" };
        var segundo = new TransferItem { Name = "2", SourcePath = @"C:\o\2", DestinationPath = @"D:\a" };
        var tercero = new TransferItem { Name = "3", SourcePath = @"C:\o\3", DestinationPath = @"D:\m" };
        var original = new[] { primero, segundo, tercero };

        // Lista guardada en el orden VISUAL (por destino), como hace SaveQueueFile.
        var visual = original.OrderBy(item => item.DestinationPath, StringComparer.OrdinalIgnoreCase).ToList();
        var guardados = visual.Select(HistoryRestore.ToHistoryItem).ToList();
        var json = System.Text.Json.JsonSerializer.Serialize(guardados);
        var leidos = System.Text.Json.JsonSerializer.Deserialize<List<HistoryItem>>(json)!;

        var montados = new List<TransferItem>();
        HistoryRestore.RestoreItemsExactly(montados, leidos, _ => true);
        Assert.Equal(3, montados.Count);

        var restaurada = montados.OrderBy(item => item.Llegada).Select(item => item.Name).ToList();
        Assert.Equal(new[] { "1", "2", "3" }, restaurada);

        // Los elementos nuevos quedan detrás de los restaurados (el contador global se ha subido).
        var nuevo = new TransferItem { Name = "nuevo" };
        Assert.True(nuevo.Llegada > montados.Max(item => item.Llegada));
    }
}
