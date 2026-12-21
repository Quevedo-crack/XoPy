using System.Drawing;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 12: la posición guardada se valida contra el monitor donde está (no contra el primario),
/// el tamaño cabe en pantallas pequeñas y el DPI (PerMonitorV2, píxeles físicos) no cambia la regla.
/// Antes, ApplyWindowGeometry solo miraba Screen.PrimaryScreen: un monitor secundario o desconectado dejaba la
/// ventana fuera de pantalla.
/// </summary>
public sealed class RondaRevision313Geometria
{
    private static readonly Rectangle Principal = new(0, 0, 1920, 1040);
    private static readonly Rectangle Izquierdo = new(-1920, 0, 1920, 1040);

    [Fact]
    public void MonitorSecundarioConCoordenadasNegativas_ConservaLaPosicion()
    {
        // Monitor a la izquierda del primario: su X es negativo. La posición guardada es válida y no se toca.
        var r = GeometriaVentana.EnMonitor(new Rectangle(-1500, 200, 900, 600), new[] { Principal, Izquierdo }, Principal);
        Assert.Equal(new Rectangle(-1500, 200, 900, 600), r);
    }

    [Fact]
    public void MonitorDesconectado_VuelveAlPrimarioYQuedaDentro()
    {
        // La ventana se guardó en un monitor que ya no existe: se recoloca dentro del primario, completa.
        var r = GeometriaVentana.EnMonitor(new Rectangle(3000, 200, 900, 600), new[] { Principal }, Principal);
        Assert.True(Principal.Contains(r), "La ventana debe quedar entera dentro del monitor primario.");
        Assert.Equal(new Rectangle(1020, 200, 900, 600), r);
    }

    [Fact]
    public void PosicionFueraDeTodo_NoEligeMonitorAjeno()
    {
        var elegido = GeometriaVentana.Elegir(new Rectangle(5000, 5000, 100, 100), new[] { Izquierdo }, Principal);
        Assert.Equal(Principal, elegido);
    }

    [Fact]
    public void VentanaEntreDosMonitores_ElegidoEsElDeMayorSolape()
    {
        // Su esquina superior izquierda (-100,-50) queda fuera de ambos monitores: cruza 100×250 sobre el
        // izquierdo y 300×250 sobre el primario, así que gana el primario.
        var deseado = new Rectangle(-100, -50, 400, 300);
        var elegido = GeometriaVentana.Elegir(deseado, new[] { Izquierdo, Principal }, Principal);
        Assert.Equal(Principal, elegido);
    }

    [Fact]
    public void PantallaPequena_LaVentanaSeRecortaAlArea()
    {
        var pequena = new Rectangle(0, 0, 800, 600);
        var r = GeometriaVentana.EnMonitor(new Rectangle(300, 200, 1200, 900), new[] { pequena }, pequena);
        Assert.Equal(new Rectangle(0, 0, 800, 600), r);
    }

    [Fact]
    public void Escala200_PosicionFisicaSeMeteDentroDelArea()
    {
        // 200 % (PerMonitorV2): el área y la posición son píxeles físicos; no se confunden con píxeles lógicos.
        var fisico = new Rectangle(0, 0, 3840, 2080);
        var r = GeometriaVentana.EnMonitor(new Rectangle(3800, 2060, 1200, 838), new[] { fisico }, fisico);
        Assert.Equal(new Rectangle(2640, 1242, 1200, 838), r);
        Assert.True(fisico.Contains(r));
    }

    [Fact]
    public void PosicionValida_NoSeMueve_AsiQueNoHaySaltoAlArrancar()
    {
        var deseado = new Rectangle(120, 80, 1100, 700);
        var r = GeometriaVentana.EnMonitor(deseado, new[] { Principal }, Principal);
        Assert.Equal(deseado, r);
    }

    [Fact]
    public void CompactStartSize_RespetaElMinimoDeLaBarra()
    {
        // Diseño: la vista reducida nunca es más estrecha que lo que pide la barra de botones, aunque el área
        // de trabajo sea menor. El recorte a la pantalla lo hace EnMonitor (ver arriba) con el mínimo ajustado.
        var tamano = MainForm.CompactStartSize(520, 150, 400);
        Assert.Equal(520, tamano.Width);
        Assert.Equal(150, tamano.Height);
    }
}
