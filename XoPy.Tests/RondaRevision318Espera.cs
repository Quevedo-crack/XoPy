using System;
using System.Collections.Generic;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.8 (mover/copiar en la misma lista): un elemento sin destino elegido que ya estaba en la lista queda
/// EN ESPERA. No hereda la carpeta que llega después ni la acción de lo añadido después.
/// </summary>
public sealed class RondaRevision318Espera
{
    private static TransferItem Item(string nombre) =>
        new() { SourcePath = @"C:\origen\" + nombre, RelativePath = nombre, State = ItemState.Pending };

    [Fact]
    public void EsperarPendientes_MarcaLosPendientesSinCarpetaSalvoLosNuevos()
    {
        var lista = new TransferList { Name = "L", Destination = string.Empty };
        var a = Item("a.txt");
        var nuevo = Item("n.txt");
        var propio = Item("p.txt");
        propio.DestinationRoot = @"D:\propio";
        lista.Items.Add(a);
        lista.Items.Add(nuevo);
        lista.Items.Add(propio);

        MainForm.EsperarPendientesSinCarpeta(lista.Items, new HashSet<Guid> { nuevo.Id });

        Assert.True(a.EsperaDestino);
        Assert.False(nuevo.EsperaDestino);
        Assert.False(propio.EsperaDestino);
    }

    [Fact]
    public void ElQueEspera_NoHeredaElDestinoDeLaLista()
    {
        var a = Item("a.txt");
        a.EsperaDestino = true;

        MainForm.PinUnpinnedItems(new[] { a }, @"E:\nuevo");

        Assert.Null(a.DestinationRoot);
    }

    [Fact]
    public void ListaSinDestino_LoQueLlegaDespues_NoLoRecibeElQueEspera()
    {
        var lista = new TransferList { Name = "L", Destination = string.Empty };
        var a = Item("a.txt");
        var nuevo = Item("n.txt");
        lista.Items.Add(a);
        lista.Items.Add(nuevo);

        var cambio = MainForm.FijarDestinoTrasAnadir(lista, @"E:\nuevo", new HashSet<Guid> { nuevo.Id }, enMarcha: false);

        Assert.False(cambio);
        Assert.Equal(string.Empty, lista.Destination);
        Assert.True(a.EsperaDestino);
        Assert.Null(a.DestinationRoot);
        Assert.Equal(@"E:\nuevo", nuevo.DestinationRoot);
        Assert.False(nuevo.EsperaDestino);
    }
}
