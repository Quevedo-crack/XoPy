using System.IO;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Comprobaciones de destino al escribir y del espacio libre por carpeta.</summary>
public class ComprobacionesDeDestino
{
    [Fact]
    public void CarpetaDentroDeLaRaiz_SigueDentro()
    {
        // Una carpeta que todavía no existe, dentro de la raíz (que sí existe): no es una unión, debe pasar.
        var raiz = Path.Combine(Path.GetTempPath(), "xopy-prueba-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(raiz);
        try
        {
            Assert.True(RutasProtegidas.EstaDentroDeRaiz(Path.Combine(raiz, "App", "Plugins"), raiz));
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }

    [Fact]
    public void CarpetaFueraDeLaRaiz_SeNiega()
    {
        // Una carpeta de otra parte del disco no está dentro de la raíz elegida.
        var raiz = Path.Combine(Path.GetTempPath(), "xopy-prueba-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(raiz);
        try
        {
            var fuera = Path.Combine(Path.GetPathRoot(Path.GetFullPath(raiz))!, "XoPy-no-existe", "Plugins");
            Assert.False(RutasProtegidas.EstaDentroDeRaiz(fuera, raiz));
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }

    [Fact]
    public void EspacioLibre_DeUnaCarpetaNoCreadaTodavia_SeLee()
    {
        // La carpeta aún no existe: se mira la más cercana que exista (no la raíz de la unidad).
        var nueva = Path.Combine(Path.GetTempPath(), "xopy-no-creada-" + Guid.NewGuid().ToString("N"), "x");
        Assert.True(CopyEngine.FreeBytesFor(nueva) >= 0);
    }
}
