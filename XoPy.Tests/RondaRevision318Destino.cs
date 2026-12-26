using System;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// CORRECCIÓN 3.1.8: lo que se escribe en la caja de destino no redirige en silencio a lo que ya estaba
/// en la lista sin carpeta propia. Antes, cada tecla cambiaba el destino de la lista y lo pendiente
/// (sin carpeta propia) salía en la carpeta nueva, aunque se hubiera elegido para otro elemento.
/// </summary>
public sealed class RondaRevision318Destino
{
    private static TransferList ListaConDestino(string destino)
    {
        var lista = new TransferList { Name = "L", Destination = destino };
        lista.Items.Add(new TransferItem { SourcePath = @"C:\origen\a.txt", RelativePath = "a.txt" });
        return lista;
    }

    [Fact]
    public void EscribirOtroDestino_FijaLoPendienteAlAnterior()
    {
        var lista = ListaConDestino(@"D:\uno");
        MainForm.CambiarDestinoEscrito(lista, @"E:\dos");

        Assert.Equal(@"E:\dos", lista.Destination);
        Assert.Equal(@"D:\uno", lista.Items[0].DestinationRoot);
    }

    [Fact]
    public void TecleoSucesivo_NoFijaDestinosIntermedios()
    {
        var lista = ListaConDestino(@"D:\uno");
        // Cada pulsación repite la llamada: lo primero se fija al destino original y no cambia después.
        MainForm.CambiarDestinoEscrito(lista, @"D:\unox");
        MainForm.CambiarDestinoEscrito(lista, @"D:\unoxy");
        MainForm.CambiarDestinoEscrito(lista, @"D:\unoxyz");

        Assert.Equal(@"D:\uno", lista.Items[0].DestinationRoot);
        Assert.Equal(@"D:\unoxyz", lista.Destination);
    }

    [Fact]
    public void ElementoConCarpetaPropia_NoSeToca()
    {
        var lista = ListaConDestino(@"D:\uno");
        lista.Items[0].DestinationRoot = @"F:\propio";
        MainForm.CambiarDestinoEscrito(lista, @"E:\dos");

        Assert.Equal(@"F:\propio", lista.Items[0].DestinationRoot);
    }

    [Fact]
    public void ElementoCompletado_NoSeFija()
    {
        var lista = ListaConDestino(@"D:\uno");
        lista.Items[0].State = ItemState.Completed;
        MainForm.CambiarDestinoEscrito(lista, @"E:\dos");

        Assert.Null(lista.Items[0].DestinationRoot);
    }

    [Fact]
    public void ListaSinDestino_LosPendientesSiguenAlNuevo()
    {
        // Sin destino anterior no hay a qué fijar: es la elección de la lista, como siempre.
        var lista = ListaConDestino(string.Empty);
        MainForm.CambiarDestinoEscrito(lista, @"E:\dos");

        Assert.Null(lista.Items[0].DestinationRoot);
        Assert.Equal(@"E:\dos", lista.Destination);
    }

    [Fact]
    public void MismoDestino_NoCambiaNada()
    {
        var lista = ListaConDestino(@"D:\uno");
        MainForm.CambiarDestinoEscrito(lista, @"D:\uno  ");

        Assert.Null(lista.Items[0].DestinationRoot);
        Assert.Equal(@"D:\uno", lista.Destination);
    }
}
