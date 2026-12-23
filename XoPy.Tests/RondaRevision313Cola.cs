using System;
using System.Collections.Generic;
using System.Linq;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 8: «Volver a la cola» sobre una CARPETA devuelve sus descendientes «Sin copiar»
/// (Cancelado, Saltado o Fallido), en varios niveles; nunca un Completado, nunca dos veces, y conserva destinos.
/// </summary>
public sealed class RondaRevision313Cola
{
    private static TransferItem Item(ItemKind kind, ItemState estado, TransferItem? padre, string nombre, string destino) => new()
    {
        Kind = kind,
        State = estado,
        ParentId = padre?.Id,
        Depth = padre is null ? 0 : padre.Depth + 1,
        SourcePath = @"C:\origen\" + nombre,
        RelativePath = nombre,
        DestinationPath = destino,
        DestinationRoot = @"D:\destino",
        SizeBytes = 100,
        TransferredBytes = 40,
        Error = "motivo",
    };

    private static (TransferItem carpeta, TransferItem subcarpeta, TransferItem cancelado, TransferItem saltado,
        TransferItem fallido, TransferItem completado, TransferItem nietoFallido, TransferItem entradaCancelada,
        List<TransferItem> todos) Arbol()
    {
        var carpeta = Item(ItemKind.Folder, ItemState.Pending, null, "carpeta", @"D:\destino\carpeta");
        var cancelado = Item(ItemKind.File, ItemState.Cancelled, carpeta, "carpeta\\a.txt", @"D:\destino\carpeta\a.txt");
        var saltado = Item(ItemKind.File, ItemState.Skipped, carpeta, "carpeta\\b.txt", @"D:\destino\carpeta\b.txt");
        var completado = Item(ItemKind.File, ItemState.Completed, carpeta, "carpeta\\c.txt", @"D:\destino\carpeta\c.txt");
        var fallido = Item(ItemKind.File, ItemState.Failed, carpeta, "carpeta\\d.txt", @"D:\destino\carpeta\d.txt");
        var subcarpeta = Item(ItemKind.Folder, ItemState.Pending, carpeta, "carpeta\\sub", @"D:\destino\carpeta\sub");
        var nietoFallido = Item(ItemKind.File, ItemState.Failed, subcarpeta, "carpeta\\sub\\e.txt", @"D:\destino\carpeta\sub\e.txt");
        var entradaCancelada = Item(ItemKind.DirectoryEntry, ItemState.Cancelled, subcarpeta, "carpeta\\sub\\vacia", @"D:\destino\carpeta\sub\vacia");
        var todos = new List<TransferItem> { carpeta, cancelado, saltado, completado, fallido, subcarpeta, nietoFallido, entradaCancelada };
        return (carpeta, subcarpeta, cancelado, saltado, fallido, completado, nietoFallido, entradaCancelada, todos);
    }

    [Fact]
    public void SeleccionarUnaCarpeta_DevuelveSusDescendientesSinCopiarDeTodosLosNiveles()
    {
        var (carpeta, _, cancelado, saltado, fallido, completado, nieto, entrada, todos) = Arbol();

        var candidatos = MainForm.UncopiedWithDescendants(new[] { carpeta }, todos);

        var ids = candidatos.Select(i => i.Id).ToHashSet();
        Assert.Equal(5, candidatos.Count);
        Assert.Contains(cancelado.Id, ids);
        Assert.Contains(saltado.Id, ids);
        Assert.Contains(fallido.Id, ids);
        Assert.Contains(nieto.Id, ids);
        Assert.Contains(entrada.Id, ids);
        Assert.DoesNotContain(completado.Id, ids);
        Assert.All(candidatos, i => Assert.NotEqual(ItemKind.Folder, i.Kind));
    }

    [Fact]
    public void CarpetaMasHijoSeleccionados_NoDuplica()
    {
        var (carpeta, _, cancelado, _, _, _, nieto, _, todos) = Arbol();

        var candidatos = MainForm.UncopiedWithDescendants(new[] { carpeta, cancelado, cancelado, nieto }, todos);

        Assert.Equal(candidatos.Count, candidatos.Select(i => i.Id).Distinct().Count());
        Assert.Equal(5, candidatos.Count);
    }

    [Fact]
    public void SinCarpeta_SoloLosElementosSeleccionadosQueSeanSinCopiar()
    {
        var (_, _, cancelado, _, _, completado, _, _, todos) = Arbol();

        var candidatos = MainForm.UncopiedWithDescendants(new[] { cancelado, completado }, todos);

        Assert.Single(candidatos);
        Assert.Same(cancelado, candidatos[0]);
    }

    [Fact]
    public void Reabrir_NoTocaLoCopiadoNiLosDestinos()
    {
        var (carpeta, _, cancelado, _, fallido, completado, _, _, todos) = Arbol();
        var destinoAntes = todos.ToDictionary(i => i.Id, i => i.DestinationPath);
        var copiadoAntes = completado.TransferredBytes;

        var devueltos = MainForm.ReopenUncopied(MainForm.UncopiedWithDescendants(new[] { carpeta }, todos));

        Assert.Equal(5, devueltos.Count);
        Assert.Equal(ItemState.Pending, cancelado.State);
        Assert.Equal(ItemState.Pending, fallido.State);
        Assert.Equal(ItemState.Completed, completado.State);
        Assert.Equal(copiadoAntes, completado.TransferredBytes);
        foreach (var item in todos)
            Assert.Equal(destinoAntes[item.Id], item.DestinationPath);
    }

    [Fact]
    public void CarpetaSinNingunDescendienteSinCopiar_NoDevuelveNada()
    {
        var carpeta = Item(ItemKind.Folder, ItemState.Pending, null, "vacia", @"D:\destino\vacia");
        var hijo = Item(ItemKind.File, ItemState.Completed, carpeta, "vacia\\x.txt", @"D:\destino\vacia\x.txt");

        var candidatos = MainForm.UncopiedWithDescendants(new[] { carpeta }, new[] { carpeta, hijo });

        Assert.Empty(candidatos);
    }
}
