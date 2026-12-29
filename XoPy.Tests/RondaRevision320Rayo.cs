using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.2.0: el modo del rayo se guarda en el motor sin mezclarse. Manual nunca queda marcado como automático.
/// </summary>
public sealed class RondaRevision320Rayo
{
    [Fact]
    public void ManualApagado_NoEsAutomatico_YUnArchivo()
    {
        var engine = new CopyEngine();
        engine.ApplyMultiThreadMode(auto: false, on: false);
        Assert.False(engine.AutoOn);
        Assert.Equal(1, engine.TargetParallelism);
    }

    [Fact]
    public void Automatico_EsAutomatico()
    {
        var engine = new CopyEngine();
        engine.ApplyMultiThreadMode(auto: true, on: true);
        Assert.True(engine.AutoOn);
    }
}
