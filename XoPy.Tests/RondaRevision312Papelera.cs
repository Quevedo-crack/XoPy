using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>P1 (4): la Papelera solo cuenta como éxito si Windows terminó y el origen desapareció.</summary>
public class RondaRevision312Papelera
{
    [Fact]
    public void Papelera_AbortadaOQueSigueExistiendoEsFallo()
    {
        Assert.True(ShellFile.ResultadoPapelera(0, 0, false));
        // El usuario cancela el aviso de Windows: no es un éxito aunque el código sea 0.
        Assert.False(ShellFile.ResultadoPapelera(0, 1, false));
        // Windows dice que fue bien, pero el origen sigue ahí: no se da por borrado.
        Assert.False(ShellFile.ResultadoPapelera(0, 0, true));
        Assert.False(ShellFile.ResultadoPapelera(1, 0, false));
    }
}
