using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.2.5: pruebas de comportamiento por defecto corregido (petición de la prueba en Windows).
/// </summary>
public sealed class RondaRevision325Fallos
{
    // Cola cargada con copiados Y pendientes: debe quedar parada para que aparezca «Reanudar».
    [Fact]
    public void ColaCargadaAMedias_QuedaParada_ParaQueAparezcaReanudar()
    {
        var estados = new[] { ItemState.Completed, ItemState.Completed, ItemState.Pending };
        Assert.True(ParadaDeCola.DebeQuedarParada(estados, @"E:\destino"));
    }

    [Fact]
    public void ColaCargadaConCancelados_TambienQuedaParada()
    {
        var estados = new[] { ItemState.Completed, ItemState.Cancelled };
        Assert.True(ParadaDeCola.DebeQuedarParada(estados, @"E:\destino"));
    }

    [Fact]
    public void ColaSinNadaCopiado_NoQuedaParada()
    {
        var estados = new[] { ItemState.Pending, ItemState.Pending };
        Assert.False(ParadaDeCola.DebeQuedarParada(estados, @"E:\destino"));
    }

    [Fact]
    public void ColaCompletaDelTodo_NoQuedaParada()
    {
        var estados = new[] { ItemState.Completed, ItemState.Completed };
        Assert.False(ParadaDeCola.DebeQuedarParada(estados, @"E:\destino"));
    }

    [Fact]
    public void ColaSinDestino_NoQuedaParada()
    {
        var estados = new[] { ItemState.Completed, ItemState.Pending };
        Assert.False(ParadaDeCola.DebeQuedarParada(estados, ""));
    }
}
