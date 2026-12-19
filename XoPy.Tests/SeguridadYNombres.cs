using System.IO;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Carpetas protegidas, listas temporales y nombres largos (revisión de seguridad de 3.0.1).</summary>
public class SeguridadYNombres
{
    [Theory]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"C:\Program Files\XoPy")]
    [InlineData(@"C:\ProgramData\algo")]
    public void CarpetasDelSistema_SonProtegidas(string ruta)
    {
        Assert.True(RutasProtegidas.EsProtegida(ruta));
    }

    [Fact]
    public void CarpetaDeUsuarioNormal_NoEsProtegida()
    {
        var mia = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documentos", "copias");
        Assert.False(RutasProtegidas.EsProtegida(mia));
    }

    [Fact]
    public void RecursoDeRed_NoSeMarcaComoProtegido()
    {
        Assert.False(RutasProtegidas.EsProtegida(@"\\servidor\compartida\carpeta"));
    }

    [Fact]
    public void ListaAjena_NoSeLeeNiSeBorra()
    {
        var ajena = Path.Combine(Path.GetTempPath(), "lista-ajena-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        File.WriteAllText(ajena, Path.GetTempPath());
        try
        {
            Assert.Empty(ListasTemporales.Leer(ajena));
            Assert.False(ListasTemporales.Borrar(ajena));
            Assert.True(File.Exists(ajena));
        }
        finally { File.Delete(ajena); }
    }

    [Fact]
    public void ListaPropia_SeLeeYSeBorra()
    {
        var propia = ListasTemporales.Crear(new[] { @"C:\uno.bin", @"C:\dos.bin" });
        Assert.Equal(new[] { @"C:\uno.bin", @"C:\dos.bin" }, ListasTemporales.Leer(propia));
        Assert.True(ListasTemporales.Borrar(propia));
        Assert.False(File.Exists(propia));
    }

    [Fact]
    public void TemporalDeNombreLargo_NoPasaDe255()
    {
        var nombre = new string('n', 240) + ".bin";
        var temporal = CopyEngine.TempName(nombre, "xopy-part");
        Assert.True(temporal.Length + 1 <= 255, $"temporal de {temporal.Length} caracteres");
    }

    [Fact]
    public void TemporalDeNombreNormal_ConservaElFormatoDeLaReanudacion()
    {
        Assert.Equal(".informe.pdf.xopy-part", CopyEngine.TempName("informe.pdf", "xopy-part"));
    }

    [Theory]
    [InlineData(@"C:\carpeta", @"\\?\C:\carpeta")]
    [InlineData(@"\\servidor\recurso", @"\\?\UNC\servidor\recurso")]
    [InlineData(@"\\?\C:\ya", @"\\?\C:\ya")]
    public void RutaLarga_AñadePrefijoSoloCuandoHaceFalta(string entrada, string esperada)
    {
        Assert.Equal(esperada, CopyEngine.RutaLarga(entrada));
    }

    [Fact]
    public void OrdenNatural_PonePrimeroArchivo2()
    {
        var ordenado = new[] { "archivo10", "archivo2", "archivo1" }.OrderBy(x => x, Comparer<string>.Create(OrdenNatural.Comparar)).ToArray();
        Assert.Equal(new[] { "archivo1", "archivo2", "archivo10" }, ordenado);
    }
    [Fact]
    public void SinEspacio_ConArchivoAntiguoEnDestino_ExplicaLasOpciones()
    {
        var dir = Path.Combine(Path.GetTempPath(), "xopy-espacio-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var target = Path.Combine(dir, "antiguo.bin");
            File.WriteAllText(target, "viejo");
            var texto = CopyEngine.Describe(new IOException("disco lleno", unchecked((int)0x80070070)), "origen.bin", target);
            Assert.Contains("sigue intacto", texto);
            Assert.Contains("Opciones:", texto);
            Assert.Contains("Reintentar", texto);
            Assert.Contains("Detener", texto);
        }
        finally { Directory.Delete(dir, true); }
    }
}
