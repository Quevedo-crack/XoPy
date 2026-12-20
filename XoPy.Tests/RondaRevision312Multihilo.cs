using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Punto 8: el número de archivos a la vez es el de Preferencias, no uno aleatorio ni recomendado.</summary>
public class RondaRevision312Multihilo
{
    [Fact]
    public void Multihilo_AutomaticoUsaElNumeroDePreferencias()
    {
        // Preferencias = 6. La recomendación (3) solo decide si se enciende; el número es el de Preferencias.
        Assert.Equal(6, CopyEngine.ThreadsFor(auto: true, on: true, tope: 6, recomendado: 3));
        Assert.Equal(6, CopyEngine.ThreadsFor(auto: false, on: true, tope: 6, recomendado: 3));
        Assert.Equal(1, CopyEngine.ThreadsFor(auto: false, on: false, tope: 6, recomendado: 3));
    }

    [Fact]
    public void Multihilo_AutomaticoApagadoSiNoConvieneNiUno()
    {
        Assert.Equal(1, CopyEngine.ThreadsFor(auto: true, on: true, tope: 6, recomendado: 1));
        Assert.False(CopyEngine.MultiOnFor(auto: true, on: true, recomendado: 1));
        Assert.True(CopyEngine.MultiOnFor(auto: true, on: false, recomendado: 3));
    }
}
