using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.9 (contadores): En cola, Sin copiar, Finalizados, En curso y En pausa salen de UNA pasada y cada archivo
/// cae en una sola pestaña. Las carpetas no cuentan.
/// </summary>
public sealed class RondaRevision319Contadores
{
    private static TransferItem Archivo(ItemState estado) => new() { Kind = ItemKind.File, State = estado };

    [Fact]
    public void CadaArchivoCaeEnUnaSolaPestana_YSumaElTotal()
    {
        var items = new List<TransferItem>
        {
            Archivo(ItemState.Pending),
            Archivo(ItemState.Measuring),
            Archivo(ItemState.Running),
            Archivo(ItemState.Paused),
            Archivo(ItemState.Verifying),
            Archivo(ItemState.Completed),
            Archivo(ItemState.Completed),
            Archivo(ItemState.Failed),
            Archivo(ItemState.Cancelled),
            Archivo(ItemState.Skipped),
            new TransferItem { Kind = ItemKind.Folder, State = ItemState.Pending },
        };

        var c = ContadoresDeCola.Calcular(items);

        Assert.Equal(10, c.Total);
        Assert.Equal(5, c.EnCola);
        Assert.Equal(3, c.SinCopiar);
        Assert.Equal(1, c.ConError);
        Assert.Equal(2, c.Finalizados);
        Assert.True(c.Cuadra);
    }

    [Fact]
    public void EnCursoYEnPausa_SonSubconjuntosDeEnCola_SinDobleConteo()
    {
        var items = new List<TransferItem>
        {
            Archivo(ItemState.Running),
            Archivo(ItemState.Verifying),
            Archivo(ItemState.Paused),
            Archivo(ItemState.Pending),
        };

        var c = ContadoresDeCola.Calcular(items);

        Assert.Equal(2, c.EnCurso);
        Assert.Equal(1, c.EnPausa);
        Assert.Equal(4, c.EnCola);
        Assert.Equal(0, c.Finalizados);
        Assert.True(c.Cuadra);
    }

    [Fact]
    public void ListaVacia_DaCeros()
    {
        var c = ContadoresDeCola.Calcular(new List<TransferItem>());
        Assert.Equal(0, c.Total);
        Assert.True(c.Cuadra);
    }

    [Fact]
    public void Saltado_NoCuentaComoFinalizado()
    {
        var c = ContadoresDeCola.Calcular(new List<TransferItem> { Archivo(ItemState.Skipped) });
        Assert.Equal(0, c.Finalizados);
        Assert.Equal(1, c.SinCopiar);
        Assert.Equal(0, c.ConError);
    }
}
