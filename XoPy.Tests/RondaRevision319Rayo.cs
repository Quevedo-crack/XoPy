using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.9 (rayo del multihilo): AUTOMÁTICO decide la cantidad sin tope de Preferencias y con un límite
/// de seguridad para el hardware; MANUAL ENCENDIDO usa exactamente el número configurado; el contador en
/// superíndice junto a la «A» muestra los archivos en marcha.
/// </summary>
public sealed class RondaRevision319Rayo
{
    [Fact]
    public void Automatico_NoSeLimitaPorElMaximoDePreferencias()
    {
        // Preferencias = 2, pero el copiador decide 5: en automático manda el copiador.
        Assert.Equal(5, CopyEngine.ThreadsFor(auto: true, on: false, tope: 2, recomendado: 5));
        Assert.True(CopyEngine.MultiOnFor(auto: true, on: false, recomendado: 5, tope: 2));
    }

    [Fact]
    public void Automatico_TieneUnLimiteDeSeguridadParaElHardware()
    {
        // Sin disco mecánico ni USB, dos discos SSD en volúmenes distintos: el copiador puede usar el límite.
        var r = CopyEngine.RecomendarHilos(new[] { "C:\\d" }, new[] { "D:\\o" }, CopyEngine.LimiteSeguroAutomatico,
            _ => false, _ => false, mismoVolumen: false);
        Assert.Equal(CopyEngine.LimiteSeguroAutomatico, r);
        Assert.True(CopyEngine.LimiteSeguroAutomatico >= 2);
    }

    [Fact]
    public void Manual_ApagadoEsUnArchivoYEncendidoEsElNumeroExacto()
    {
        Assert.Equal(1, CopyEngine.ThreadsFor(auto: false, on: false, tope: 6, recomendado: 6));
        Assert.Equal(6, CopyEngine.ThreadsFor(auto: false, on: true, tope: 6, recomendado: 1));
        Assert.Equal(4, CopyEngine.ThreadsFor(auto: false, on: true, tope: 4, recomendado: 8));
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "¹")]
    [InlineData(12, "¹²")]
    [InlineData(307, "³⁰⁷")]
    [InlineData(-3, "")]
    public void Superindice_MuestraElNumeroPequenoJuntoALaA(int numero, string esperado)
    {
        Assert.Equal(esperado, MainForm.Superindice(numero));
    }
}
