using System.Drawing;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Punto 2: la ventana abre ya en tamaño compacto mínimo, sin pasar por el de la última copia.</summary>
public class RondaRevision312Ventana
{
    [Fact]
    public void Ventana_ArranqueCompactoEsElMinimoCompacto()
    {
        // El ancho que pide la barra de botones (520 px aquí), no el ancho guardado de la última copia.
        var tamano = MainForm.CompactStartSize(520, 150, 1920);
        Assert.Equal(new Size(520, 150), tamano);
    }

    [Fact]
    public void Ventana_ArranqueCompactoNoSuperaLaPantalla()
    {
        // Si la pantalla es más estrecha que el mínimo, el mínimo manda (los botones no se esconden).
        var tamano = MainForm.CompactStartSize(520, 150, 400);
        Assert.Equal(new Size(520, 150), tamano);
    }
}
