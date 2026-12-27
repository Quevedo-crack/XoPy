#if XOPY_AUTOPRUEBAS
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// Guarda: el freno de velocidad de las autopruebas (MainForm.Queue) se activa con EnAutopruebas. Si una bandera
/// de autoprueba deja de estar en esa propiedad, su prueba pierde el freno y falla al medir el tiempo restante.
/// Cada bandera debe activar EnAutopruebas; una petición normal, no.
/// </summary>
public class FrenoDeAutopruebas
{
    [Fact]
    public void UsoNormal_NoEsAutoprueba()
    {
        Assert.False(new StartupRequest().EnAutopruebas);
    }

    [Theory]
    [InlineData(nameof(StartupRequest.SelfTestQueue))]
    [InlineData(nameof(StartupRequest.SelfTestMixed))]
    [InlineData(nameof(StartupRequest.SelfTestExpand))]
    [InlineData(nameof(StartupRequest.SelfTestGrande))]
    [InlineData(nameof(StartupRequest.SelfTestContinuacion))]
    [InlineData(nameof(StartupRequest.SelfTestQueueOrder))]
    [InlineData(nameof(StartupRequest.SelfTestFixes))]
    [InlineData(nameof(StartupRequest.SelfTestCancel))]
    [InlineData(nameof(StartupRequest.SelfTestRepeat))]
    public void CadaAutoprueba_EsAutoprueba(string bandera)
    {
        var request = new StartupRequest();
        var prop = typeof(StartupRequest).GetProperty(bandera);
        Assert.NotNull(prop);
        prop!.SetValue(request, true);
        Assert.True(request.EnAutopruebas, $"{bandera} debe contarse como autoprueba (freno de velocidad)");
    }
}
#endif // XOPY_AUTOPRUEBAS
