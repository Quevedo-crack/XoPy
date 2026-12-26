using System;
using System.Collections.Generic;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// CORRECCIÓN 3.1.7 (mover/copiar dentro de la misma lista): lo que ya estaba en una lista sin carpeta propia
/// no puede heredar la carpeta de un elemento añadido después. Lo añadido lleva SU carpeta; lo anterior
/// conserva la suya o pregunta al copiar.
/// </summary>
public sealed class RondaRevision317Destino
{
    private static TransferItem Item(string nombre, ItemState estado = ItemState.Pending) =>
        new() { SourcePath = @"C:\origen\" + nombre, RelativePath = nombre, State = estado };

    [Fact]
    public void ListaSinDestino_ConPendientes_LoNuevoLlevaSuCarpetaYLoAnteriorNoHereda()
    {
        var lista = new TransferList { Name = "L", Destination = string.Empty };
        var a = Item("a.txt");
        var b = Item("b.txt");
        var nuevo = Item("c.txt");
        lista.Items.Add(a);
        lista.Items.Add(b);
        lista.Items.Add(nuevo);

        var cambio = MainForm.FijarDestinoTrasAnadir(lista, @"E:\nuevo", new HashSet<Guid> { nuevo.Id }, enMarcha: false);

        Assert.False(cambio);
        Assert.Equal(string.Empty, lista.Destination);
        Assert.Null(a.DestinationRoot);
        Assert.Null(b.DestinationRoot);
        Assert.Equal(@"E:\nuevo", nuevo.DestinationRoot);
    }

    [Fact]
    public void ListaConDestino_LoAnteriorSeFijaAlDestinoDeAntes_YLaListaPasaAlNuevo()
    {
        var lista = new TransferList { Name = "L", Destination = @"D:\viejo" };
        var a = Item("a.txt");
        var nuevo = Item("c.txt");
        lista.Items.Add(a);
        lista.Items.Add(nuevo);

        var cambio = MainForm.FijarDestinoTrasAnadir(lista, @"E:\nuevo", new HashSet<Guid> { nuevo.Id }, enMarcha: false);

        Assert.True(cambio);
        Assert.Equal(@"E:\nuevo", lista.Destination);
        Assert.Equal(@"D:\viejo", a.DestinationRoot);
        Assert.Null(nuevo.DestinationRoot);
    }

    [Fact]
    public void ListaSinDestinoSinPendientesSinCarpeta_LaListaTomaElNuevoDestino()
    {
        var lista = new TransferList { Name = "L", Destination = string.Empty };
        var hecho = Item("a.txt", ItemState.Completed);
        var nuevo = Item("c.txt");
        lista.Items.Add(hecho);
        lista.Items.Add(nuevo);

        var cambio = MainForm.FijarDestinoTrasAnadir(lista, @"E:\nuevo", new HashSet<Guid> { nuevo.Id }, enMarcha: false);

        Assert.True(cambio);
        Assert.Equal(@"E:\nuevo", lista.Destination);
        Assert.Null(nuevo.DestinationRoot);
    }

    [Fact]
    public void ListaEnMarcha_NoCambiaDeCarpeta_YLoNuevoLlevaLaSuya()
    {
        var lista = new TransferList { Name = "L", Destination = @"D:\viejo" };
        var a = Item("a.txt", ItemState.Running);
        var nuevo = Item("c.txt");
        lista.Items.Add(a);
        lista.Items.Add(nuevo);

        var cambio = MainForm.FijarDestinoTrasAnadir(lista, @"E:\nuevo", new HashSet<Guid> { nuevo.Id }, enMarcha: true);

        Assert.False(cambio);
        Assert.Equal(@"D:\viejo", lista.Destination);
        Assert.Null(a.DestinationRoot);
        Assert.Equal(@"E:\nuevo", nuevo.DestinationRoot);
    }

    [Fact]
    public void ElementoConCarpetaPropia_NoSeSobrescribeAlAnadir()
    {
        // Sin pendientes sin carpeta, la lista toma el destino nuevo; el elemento con carpeta propia lo conserva.
        var lista = new TransferList { Name = "L", Destination = string.Empty };
        var propio = Item("p.txt");
        propio.DestinationRoot = @"F:\propio";
        var nuevo = Item("c.txt");
        lista.Items.Add(propio);
        lista.Items.Add(nuevo);

        var cambio = MainForm.FijarDestinoTrasAnadir(lista, @"E:\nuevo", new HashSet<Guid> { nuevo.Id }, enMarcha: false);

        Assert.True(cambio);
        Assert.Equal(@"F:\propio", propio.DestinationRoot);
        Assert.Equal(@"E:\nuevo", lista.Destination);
    }

    [Fact]
    public void PendienteSinCarpeta_CompletadoOSinRutaNoCuenta()
    {
        Assert.True(MainForm.PendienteSinCarpeta(Item("a.txt")));
        Assert.False(MainForm.PendienteSinCarpeta(Item("b.txt", ItemState.Completed)));
        var conCarpeta = Item("c.txt");
        conCarpeta.DestinationRoot = @"E:\x";
        Assert.False(MainForm.PendienteSinCarpeta(conCarpeta));
    }
}
