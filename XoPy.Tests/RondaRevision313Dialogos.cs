using System.Drawing;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 13: las medidas de los diálogos escalan con el DPI y el mínimo no supera el área de trabajo.
/// La apariencia real (pestañas en una fila, ningún control oculto, 100/125/150/200 %) se prueba a mano en Windows.
/// </summary>
public sealed class RondaRevision313Dialogos
{
    [Theory]
    [InlineData(96, 30)]    // 100 %
    [InlineData(120, 38)]   // 125 % (37,5 redondeado)
    [InlineData(144, 45)]   // 150 %
    [InlineData(192, 60)]   // 200 %
    public void AltoDePestana_EscalaConElDpi(int dpi, int esperado)
    {
        Assert.Equal(esperado, EscalaDialogos.Px(30, dpi));
    }

    [Fact]
    public void DpiNoValido_SeTomaComo100()
    {
        Assert.Equal(30, EscalaDialogos.Px(30, 0));
    }

    [Fact]
    public void Minimo_NuncaSuperaElAreaDeTrabajo()
    {
        var pequena = new Rectangle(0, 0, 1024, 600);
        var minimo = EscalaDialogos.MinimoEnArea(new Size(900, 600), pequena, 24);
        Assert.Equal(new Size(900, 576), minimo);
    }

    [Fact]
    public void Minimo_SiCabe_NoSeToca()
    {
        var grande = new Rectangle(0, 0, 1920, 1040);
        Assert.Equal(new Size(900, 600), EscalaDialogos.MinimoEnArea(new Size(900, 600), grande, 24));
    }
}
