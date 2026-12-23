using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 3 (y C-01): al confirmar, el cambio de destino se aplica con las reglas de C-01.
/// La rama «cancelar» (que no aplica nada) se garantiza por estructura (el cambio se aplica tras la última
/// pregunta) y necesita prueba manual con el diálogo real: NO está cubierta por esta clase.
/// </summary>
public sealed class RondaRevision313Destino
{
    private static TransferList ListaConDos(string destino)
    {
        var lista = new TransferList { Name = "L", Destination = destino };
        lista.Items.Add(new TransferItem { SourcePath = @"C:\origen\a.txt", RelativePath = "a.txt" });
        lista.Items.Add(new TransferItem { SourcePath = @"C:\origen\b.txt", RelativePath = "b.txt" });
        return lista;
    }

    [Fact]
    public void Confirmar_OtroDestino_FijaLosAnterioresYCambiaLaLista()
    {
        var lista = ListaConDos(@"D:\viejo");
        MainForm.AplicarCambioDeDestino(lista, new MainForm.CambioDeDestino(@"D:\viejo", @"E:\nuevo", PinearNoPropios: true));

        Assert.Equal(@"E:\nuevo", lista.Destination);
        // Los elementos que ya estaban conservan su carpeta de origen (C-01).
        Assert.All(lista.Items, i => Assert.Equal(@"D:\viejo", i.DestinationRoot));
    }

    [Fact]
    public void ElementoConDestinoPropio_NoSeSobrescribe()
    {
        var lista = ListaConDos(@"D:\viejo");
        lista.Items[0].DestinationRoot = @"F:\propio";
        MainForm.AplicarCambioDeDestino(lista, new MainForm.CambioDeDestino(@"D:\viejo", @"E:\nuevo", PinearNoPropios: true));

        Assert.Equal(@"F:\propio", lista.Items[0].DestinationRoot);
        Assert.Equal(@"D:\viejo", lista.Items[1].DestinationRoot);
    }

    [Fact]
    public void ListaSinDestino_ConfirmarFijaSoloElDestinoNuevo()
    {
        var lista = ListaConDos(string.Empty);
        MainForm.AplicarCambioDeDestino(lista, new MainForm.CambioDeDestino(string.Empty, @"E:\nuevo", PinearNoPropios: false));

        Assert.Equal(@"E:\nuevo", lista.Destination);
        Assert.All(lista.Items, i => Assert.Null(i.DestinationRoot));
    }
}
