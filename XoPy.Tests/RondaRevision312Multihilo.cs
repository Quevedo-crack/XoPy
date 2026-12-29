using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Punto 8: el número de archivos a la vez es el de Preferencias, no uno aleatorio ni recomendado.</summary>
public class RondaRevision312Multihilo
{
    [Fact]
    public void Multihilo_ManualUsaElNumeroDePreferencias()
    {
        // Preferencias = 6. En manual encendido el número es el de Preferencias, nunca el recomendado.
        Assert.Equal(6, CopyEngine.ThreadsFor(auto: false, on: true, tope: 6, recomendado: 3));
        Assert.Equal(6, CopyEngine.ThreadsFor(auto: false, on: true, tope: 6, recomendado: 1));
        Assert.Equal(1, CopyEngine.ThreadsFor(auto: false, on: false, tope: 6, recomendado: 3));
    }

    [Fact]
    public void Multihilo_AutomaticoApagadoSiNoConvieneNiUno()
    {
        Assert.Equal(1, CopyEngine.ThreadsFor(auto: true, on: true, tope: 6, recomendado: 1));
        // 3.1.9: el automático decide la cantidad; el tope de Preferencias no la limita.
        Assert.Equal(3, CopyEngine.ThreadsFor(auto: true, on: true, tope: 6, recomendado: 3));
        Assert.False(CopyEngine.MultiOnFor(auto: true, on: true, recomendado: 1));
        Assert.True(CopyEngine.MultiOnFor(auto: true, on: false, recomendado: 3));
    }
}
