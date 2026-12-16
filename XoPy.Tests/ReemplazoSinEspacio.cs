using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Reemplazar un archivo cuando no caben el antiguo y el nuevo a la vez.</summary>
public class ReemplazoSinEspacio
{
    [Fact]
    public void QuitaElAntiguo_SiSoloCabeAlQuitarlo()
    {
        // Hay 500 libres, el nuevo necesita 1200 y el antiguo ocupa 1000: quitando el antiguo caben.
        Assert.True(CopyEngine.PuedeQuitarElAntiguo(libre: 500, falta: 1200, antiguo: 1000));
    }

    [Fact]
    public void NoTocaElAntiguo_SiNiQuitandoloCabe()
    {
        // Con el antiguo quitado habría 800 libres: no alcanzan los 1200 del nuevo.
        Assert.False(CopyEngine.PuedeQuitarElAntiguo(libre: 300, falta: 1200, antiguo: 500));
    }

    [Fact]
    public void NoHaceFalta_SiCabeSinQuitarNada()
    {
        Assert.False(CopyEngine.PuedeQuitarElAntiguo(libre: 2000, falta: 1200, antiguo: 1000));
    }

    [Fact]
    public void NoSeSabe_SiNoSeLeeElDisco()
    {
        Assert.False(CopyEngine.PuedeQuitarElAntiguo(libre: -1, falta: 1200, antiguo: 1000));
    }
}
