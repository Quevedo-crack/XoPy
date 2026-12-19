using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// Regresión: el instalador fijaba el arranque con Windows según una casilla que nunca se leía
/// («autostar» frente a «autostart»), y el copiador no se desactivaba al desmarcarlo.
/// Estas pruebas fijan la interpretación de las banderas de --install-hooks.
/// </summary>
public class ArgumentosInstalador
{
    [Fact]
    public void SinBanderas_ActivaCopiadorYArranque()
    {
        var (copiador, arranque) = InstallHooks.Opciones(new[] { "--install-hooks" });
        Assert.True(copiador);
        Assert.True(arranque);
    }

    [Fact]
    public void SinArranque_DesactivaSoloElArranque()
    {
        var (copiador, arranque) = InstallHooks.Opciones(new[] { "--install-hooks", "--sin-arranque" });
        Assert.True(copiador);
        Assert.False(arranque);
    }

    [Fact]
    public void SinCopiador_DesactivaSoloElCopiador()
    {
        var (copiador, arranque) = InstallHooks.Opciones(new[] { "--install-hooks", "--sin-copiador" });
        Assert.False(copiador);
        Assert.True(arranque);
    }

    [Fact]
    public void AmbasDesmarcadas_DesactivanLosDos()
    {
        var (copiador, arranque) = InstallHooks.Opciones(new[] { "--install-hooks", "--sin-arranque", "--sin-copiador" });
        Assert.False(copiador);
        Assert.False(arranque);
    }

    [Fact]
    public void Solicitado_ReconoceElComandoSinDistinguirMayusculas()
    {
        Assert.True(InstallHooks.Solicitado(new[] { "--INSTALL-HOOKS" }));
        Assert.False(InstallHooks.Solicitado(new[] { "--tray" }));
    }

    [Fact]
    public void SoloBanderas_SoloSiNoHayOtraAccion()
    {
        Assert.True(InstallHooks.SoloBanderas(new[] { "--install-hooks", "--sin-arranque" }));
        Assert.False(InstallHooks.SoloBanderas(new[] { "--install-hooks", "--tray" }));
        Assert.False(InstallHooks.SoloBanderas(new[] { "C:\\ruta\\archivo.txt" }));
    }
}
