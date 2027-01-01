using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.2.4: con una columna fijada a mano, la siguiente columna libre absorbe el sobrante al cambiar el tamaño
/// (captura 172: «Archivo y ruta» fijada y hueco en blanco a la derecha al maximizar).
/// </summary>
public sealed class RondaRevision324Columnas
{
    private static readonly int[] Anchos = { 300, 90, 70, 100, 100, 80, 60 };

    [Fact]
    public void SinAnchosFijados_ElUltimoVisibleAbsorbe()
    {
        var manuales = new[] { 0, 0, 0, 0, 0, 0, 0 };
        Assert.Equal(6, ReparteColumnas.UltimaLibre(6, Anchos, manuales));
    }

    [Fact]
    public void UltimaFijada_AbsorbeLaAnterior()
    {
        var manuales = new[] { 0, 0, 0, 0, 0, 120, 0 };
        Assert.Equal(4, ReparteColumnas.UltimaLibre(5, Anchos, manuales));
    }

    [Fact]
    public void ColumnaOculta_SeSalta()
    {
        // Las columnas 5 y 6 están ocultas (ancho 0): se salta hacia la izquierda hasta la 4.
        var anchos = new[] { 300, 90, 70, 100, 80, 0, 0 };
        var manuales = new[] { 0, 0, 0, 0, 0, 0, 0 };
        Assert.Equal(4, ReparteColumnas.UltimaLibre(6, anchos, manuales));
    }

    [Fact]
    public void TodasLasDeLaDerechaFijadas_SinNombreLibre_AbsorbeElNombre()
    {
        var manuales = new[] { 0, 90, 70, 100, 100, 80, 60 };
        Assert.Equal(0, ReparteColumnas.UltimaLibre(6, Anchos, manuales));
    }

    [Fact]
    public void NombreFijadoYTodoLoDemasFijado_AbsorbeElNombreIgualmente()
    {
        // Nunca queda hueco: el ajuste al cambiar de tamaño es obligatorio (petición 3.2.5).
        var manuales = new[] { 300, 90, 70, 100, 100, 80, 60 };
        Assert.Equal(0, ReparteColumnas.UltimaLibre(6, Anchos, manuales));
    }
}
