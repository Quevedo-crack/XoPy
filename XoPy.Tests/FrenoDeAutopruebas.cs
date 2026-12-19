using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// Regresión: al quitar el límite de velocidad de la interfaz, el freno de las autopruebas dependía de
/// EnAutopruebas, que NO cubre SelfTestFixes, SelfTestCancel ni SelfTestRepeat. Esas pruebas perdían el freno
/// y fallaban al medir el tiempo restante. Toda autoprueba debe activar el freno; un uso normal, no.
/// </summary>
public class FrenoDeAutopruebas
{
    [Fact]
    public void UsoNormal_NoActivaElFreno()
    {
        Assert.False(new StartupRequest().NecesitaFrenoDeAutopruebas);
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
    public void CadaAutoprueba_ActivaElFreno(string bandera)
    {
        var request = new StartupRequest();
        var prop = typeof(StartupRequest).GetProperty(bandera);
        Assert.NotNull(prop);
        prop!.SetValue(request, true);
        Assert.True(request.NecesitaFrenoDeAutopruebas, $"{bandera} debe activar el freno");
    }
}
