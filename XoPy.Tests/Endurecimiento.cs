using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Auditoría complementaria: códigos Win32, errores permanentes, tubería acotada y opciones por defecto.</summary>
public class Endurecimiento
{
    [Fact]
    public void CodigoWin32_SoloSeExtraeDeHresultFacilidad7()
    {
        Assert.Equal(32, CopyEngine.Win32CodeOf(new IOException("en uso", unchecked((int)0x80070020))));
        // Un HRESULT de otra familia NO es un código Win32: no se interpreta.
        Assert.Equal(0, CopyEngine.Win32CodeOf(new IOException("otro", unchecked((int)0x80004005))));
        Assert.Equal(0, CopyEngine.Win32CodeOf(new IOException("otro", 0x0002)));
    }

    [Fact]
    public void CodigoWin32_DeWin32ExceptionUsaElCodigoNativo()
    {
        Assert.Equal(5, CopyEngine.Win32CodeOf(new Win32Exception(5)));
    }

    [Fact]
    public void ErroresPermanentes_NoSeReintentan()
    {
        Assert.True(CopyEngine.EsErrorPermanente(new FileNotFoundException("no")));
        Assert.True(CopyEngine.EsErrorPermanente(new DirectoryNotFoundException("no")));
        Assert.True(CopyEngine.EsErrorPermanente(new PathTooLongException("largo")));
        // Acceso denegado y «en uso» sí son transitorios (antivirus, otro programa): se reintentan.
        Assert.False(CopyEngine.EsErrorPermanente(new IOException("acceso", unchecked((int)0x80070005))));
        Assert.False(CopyEngine.EsErrorPermanente(new IOException("en uso", unchecked((int)0x80070020))));
    }

    [Fact]
    public void BorradoSeguro_CarpetaIlegibleSeReportaNoSeOculta()
    {
        // Una carpeta que no se puede leer NO puede desaparecer en silencio del recorrido de
        // borrado: se reporta para que el origen se conserve (antes se saltaba y luego se borraba).
        var ruta = Path.Combine(Path.GetTempPath(), "xopy-no-existe-" + Guid.NewGuid().ToString("N"));
        var avisos = new List<string>();
        var archivos = CopyEngine.EnumerateFiles(ruta, avisos.Add).ToList();
        Assert.Empty(archivos);
        Assert.Contains(ruta, avisos);
    }

    [Fact]
    public void DestinoDeLista_LoYaAnadidoConservaSuCarpetaAlCambiarla()
    {
        // Cambiar el destino de una lista parada solo debe valer para lo NUEVO. Lo que ya estaba
        // (sin carpeta propia) se fija a su destino anterior; lo que tenía carpeta propia la conserva.
        var viejo = new TransferItem
        {
            Kind = ItemKind.File, Operation = OperationType.Copy,
            SourcePath = @"C:\origen\a.bin", RelativePath = "a.bin", State = ItemState.Pending,
        };
        var propio = new TransferItem
        {
            Kind = ItemKind.File, Operation = OperationType.Copy,
            SourcePath = @"C:\origen\b.bin", RelativePath = "b.bin", State = ItemState.Pending,
            DestinationRoot = @"D:\propia",
        };
        var terminado = new TransferItem
        {
            Kind = ItemKind.File, Operation = OperationType.Copy,
            SourcePath = @"C:\origen\c.bin", RelativePath = "c.bin", State = ItemState.Completed,
        };
        MainForm.PinUnpinnedItems(new[] { viejo, propio, terminado }, @"E:\anterior");
        Assert.Equal(@"E:\anterior", viejo.DestinationRoot);
        Assert.Equal(@"D:\propia", propio.DestinationRoot);
        Assert.Null(terminado.DestinationRoot);
    }

    [Fact]
    public void Multihilo_AutomaticoRecomiendaYManualManda()
    {
        // Automático: lo que recomienda XoPy (USB o mecánico = uno; SSD = el tope).
        Assert.Equal(1, CopyEngine.ThreadsFor(auto: true, on: false, tope: 4, recomendado: 1, autoCount: false));
        Assert.Equal(4, CopyEngine.ThreadsFor(auto: true, on: false, tope: 4, recomendado: 4, autoCount: false));
        Assert.Equal(2, CopyEngine.ThreadsFor(auto: true, on: false, tope: 4, recomendado: 2, autoCount: true));
        // Manual «sí»: el número de Preferencias aunque la recomendación diga uno (USB incluido).
        Assert.Equal(4, CopyEngine.ThreadsFor(auto: false, on: true, tope: 4, recomendado: 1, autoCount: true));
        // Manual «no»: uno aunque la recomendación diga varios.
        Assert.Equal(1, CopyEngine.ThreadsFor(auto: false, on: false, tope: 4, recomendado: 4, autoCount: false));
    }

    [Fact]
    public void Tuberia_LeeUnaLineaCompleta()
    {
        using var reader = new StringReader("{\"a\":1}\r\nresto");
        var linea = IpcServer.LeerLineaAcotada(reader, 1024).GetAwaiter().GetResult();
        Assert.Equal("{\"a\":1}", linea);
    }

    [Fact]
    public void Tuberia_MensajeIncompletoDevuelveNull()
    {
        using var reader = new StringReader("sin salto de linea");
        Assert.Null(IpcServer.LeerLineaAcotada(reader, 1024).GetAwaiter().GetResult());
    }

    [Fact]
    public async Task Tuberia_PeticionDemasiadoLargaSeRechaza()
    {
        using var reader = new StringReader(new string('x', 200) + "\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => IpcServer.LeerLineaAcotada(reader, 100));
    }

    [Fact]
    public void Limite_SinLimiteNoEspera()
    {
        var engine = new CopyEngine();
        Assert.Equal(0, engine.ThrottleDelayMs(1024 * 1024, 0));
        Assert.Equal(0, engine.ThrottleDelayMs(0, 1024));
    }

    [Fact]
    public void Reemplazo_LaAutorizacionNoViene_PorDefecto()
    {
        Assert.False(new EngineOptions().ReplaceSpaceAuthorized);
    }
}
