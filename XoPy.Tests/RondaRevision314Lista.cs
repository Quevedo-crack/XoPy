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
        var sortQueue = Bloque(Codigo("MainForm.Queue.cs"), "private void SortQueue(QueueSortField field, bool invert = false)", "private void SortAllFilesBySize(");
        Assert.Contains("left.Llegada.CompareTo(right.Llegada)", sortQueue);
        Assert.DoesNotContain("originalPosition", sortQueue);
    }

    [Fact]
    public void Menu_OfreceElOrdenInicialDeLaLista()
    {
        var menu = Codigo("MainForm.cs");
        Assert.Contains("SortQueue(QueueSortField.Arrival)", menu);
    }
}
