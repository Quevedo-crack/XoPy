using System.Collections.Generic;
using System.IO;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 15: el indicador de multihilo refleja el número EFECTIVO de hilos; el modo automático mira
/// TODOS los volúmenes; «mismo volumen» es el volumen real (GUID), no la letra. Los benchmarks (Native, Managed,
/// Robocopy con 1, 2, 4 y máximo hilos) NO están en esta suite: necesitan discos reales y se hacen en hardware.
/// </summary>
public sealed class RondaRevision313Multihilo
{
    [Fact]
    public void Indicador_NoDiceMultihiloSiElEfectivoEsUno()
    {
        // Automático (3.1.9): el tope de Preferencias no limita el automático; con recomendación 3 hay varios.
        Assert.True(CopyEngine.MultiOnFor(auto: true, on: true, recomendado: 3, tope: 1));
        // Automático con recomendación 1: un archivo a la vez → apagado.
        Assert.False(CopyEngine.MultiOnFor(auto: true, on: true, recomendado: 1, tope: 4));
        // Manual encendido pero con tope 1: tampoco es multihilo.
        Assert.False(CopyEngine.MultiOnFor(auto: false, on: true, recomendado: 3, tope: 1));
        // Con tope 4 sí lo es.
        Assert.True(CopyEngine.MultiOnFor(auto: true, on: false, recomendado: 3, tope: 4));
        Assert.True(CopyEngine.MultiOnFor(auto: false, on: true, recomendado: 1, tope: 4));
    }

    [Fact]
    public void Automatico_MiraTodosLosDestinos_NoSoloElPrimero()
    {
        // El primer destino es SSD y el segundo es USB: uno, aunque el primero no lo sea.
        var extraibles = new HashSet<string> { "E:\\" };
        var r = CopyEngine.RecomendarHilos(new[] { "C:\\d", "E:\\d" }, new[] { "C:\\o" }, 4,
            _ => false, ruta => extraibles.Contains(ruta[..3]), mismoVolumen: false);
        Assert.Equal(1, r);
    }

    [Fact]
    public void Automatico_MiraTodosLosOrigenes_NoSoloElPrimero()
    {
        // El primer origen es SSD y el segundo es mecánico: como mucho dos.
        var mecanicos = new HashSet<string> { "D:\\" };
        var r = CopyEngine.RecomendarHilos(new[] { "C:\\d" }, new[] { "C:\\o1", "D:\\o2" }, 4,
            ruta => mecanicos.Contains(ruta[..3]), _ => false, mismoVolumen: false);
        Assert.Equal(2, r);
    }

    [Fact]
    public void MismoVolumen_DestinoMecanico_UnoYSSD_ElPedido()
    {
        Assert.Equal(1, CopyEngine.RecomendarHilos(new[] { "C:\\d" }, new[] { "C:\\o" }, 4,
            _ => true, _ => false, mismoVolumen: true));
        Assert.Equal(4, CopyEngine.RecomendarHilos(new[] { "C:\\d" }, new[] { "C:\\o" }, 4,
            _ => false, _ => false, mismoVolumen: true));
    }

    [Fact]
    public void NuncaSubeDelPedido()
    {
        Assert.Equal(1, CopyEngine.RecomendarHilos(new[] { "C:\\d" }, new[] { "C:\\o" }, 0,
            _ => false, _ => false, mismoVolumen: false));
    }

    [Fact]
    public void MismaCarpeta_YSubcarpeta_SonElMismoVolumen()
    {
        // Mismo disco real: la identidad (GUID de volumen) coincide para una carpeta y su subcarpeta.
        var raiz = Path.Combine(Path.GetTempPath(), "xopy-r313-vol-" + System.Guid.NewGuid().ToString("N")[..8]);
        var sub = Path.Combine(raiz, "sub");
        Directory.CreateDirectory(sub);
        try
        {
            Assert.Equal(Storage.IdentidadDeVolumen(raiz), Storage.IdentidadDeVolumen(sub));
            Assert.False(Storage.IdentidadDeVolumen(raiz).StartsWith("?", System.StringComparison.Ordinal));
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }

    [Fact]
    public void RutaInexistente_SeResuelveConSuVolumenExistente()
    {
        // Una carpeta que aún no existe (destino nuevo) está en el volumen de su ancestro existente.
        var raiz = Path.Combine(Path.GetTempPath(), "xopy-r313-vol2-" + System.Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(raiz);
        try
        {
            var nueva = Path.Combine(raiz, "no", "existe", "aun");
            Assert.Equal(Storage.IdentidadDeVolumen(raiz), Storage.IdentidadDeVolumen(nueva));
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }
}
