using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.9 (límite de velocidad): un bloque grande paga su tiempo entero. Antes la espera se recortaba a 200 ms,
/// así que con varios archivos a la vez la copia iba mucho más rápido que el límite.
/// </summary>
public sealed class RondaRevision319Limite
{
    [Fact]
    public void BloqueGrande_PagaSuTiempoEntero()
    {
        var engine = new CopyEngine();
        // 2 MiB con límite de 1 MiB/s: son unos 2 s de espera, no 200 ms.
        var espera = engine.ThrottleDelayMs(2 * 1024 * 1024, 1024 * 1024);
        Assert.InRange(espera, 1900, 2000);
    }

    [Fact]
    public void Esperas_SeSumanParaElMismoPresupuesto()
    {
        var engine = new CopyEngine();
        var primera = engine.ThrottleDelayMs(1024 * 1024, 1024 * 1024);
        var segunda = engine.ThrottleDelayMs(1024 * 1024, 1024 * 1024);
        Assert.True(segunda > primera, $"la segunda espera ({segunda} ms) debe ser mayor que la primera ({primera} ms)");
    }
}
