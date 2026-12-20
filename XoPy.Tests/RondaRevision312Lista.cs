using System.IO;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Punto 3: lista detenida / en pausa (porcentaje, «Sin copiar», «Saltar» en pausa).</summary>
public sealed class RondaRevision312Lista : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-r312-lista-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _origen;
    private readonly string _destino;

    public RondaRevision312Lista()
    {
        _origen = Path.Combine(_root, "origen");
        _destino = Path.Combine(_root, "destino");
        Directory.CreateDirectory(_origen);
        Directory.CreateDirectory(_destino);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private TransferItem Archivo(string nombre, int tamano, ItemState estado)
    {
        var ruta = Path.Combine(_origen, nombre);
        File.WriteAllBytes(ruta, new byte[tamano]);
        return new TransferItem
        {
            Kind = ItemKind.File,
            Operation = OperationType.Copy,
            RequestedOperation = OperationType.Copy,
            SourcePath = ruta,
            RelativePath = nombre,
            SizeBytes = tamano,
            State = estado,
        };
    }

    private EngineOptions Opciones() => new()
    {
        Destination = _destino,
        Destinations = new List<string> { _destino },
        Conflict = ConflictPolicy.Overwrite,
        OnError = ErrorPolicy.Skip,
        Parallelism = 1,
        PreserveTimestamps = false,
        Engine = CopyEngineKind.Managed,
        UseRecycleBin = false,
    };

    private static void Esperar(CopyEngine engine)
    {
        var limite = DateTime.UtcNow.AddSeconds(60);
        while (engine.IsRunning && DateTime.UtcNow < limite) Thread.Sleep(20);
    }

    [Fact]
    public void Reanudar_ConservaElPorcentajeYNoRepiteLoSaltado()
    {
        // A: copiado (1000) · B: saltado (500) · C: pendiente (2000). Al reanudar, el progreso parte de
        // 1500 de 3500 (no de 0), B no se vuelve a copiar y A sigue copiado.
        var a = Archivo("a.bin", 1000, ItemState.Completed);
        var b = Archivo("b.bin", 500, ItemState.Skipped);
        var c = Archivo("c.bin", 2000, ItemState.Pending);
        var engine = new CopyEngine();
        engine.HoldOnNextStart();
        Assert.True(engine.Start(new[] { a, b, c }, Opciones()));

        Assert.Equal(1500, engine.DoneBytes);
        Assert.Equal(3500, engine.TotalBytes);
        Assert.Equal(ItemState.Pending, c.State);

        engine.SetPaused(false);
        Esperar(engine);

        Assert.Equal(ItemState.Completed, c.State);
        Assert.Equal(ItemState.Completed, a.State);
        Assert.Equal(ItemState.Skipped, b.State);
        Assert.False(File.Exists(Path.Combine(_destino, "b.bin")), "Lo saltado no debe copiarse al reanudar.");
        Assert.Equal(3500, engine.DoneBytes);
    }

    [Fact]
    public void SaltarEnPausa_MarcaElSiguienteAlMomento()
    {
        // «Saltar» con la copia en PAUSA: el siguiente archivo pasa a «Saltado» en el acto (se ve en la
        // lista), sin esperar a reanudar. Al reanudar no se copia y los demás sí.
        var a = Archivo("a.bin", 1000, ItemState.Pending);
        var b = Archivo("b.bin", 1000, ItemState.Pending);
        var c = Archivo("c.bin", 1000, ItemState.Pending);
        var engine = new CopyEngine();
        engine.HoldOnNextStart();
        Assert.True(engine.Start(new[] { a, b, c }, Opciones()));

        Assert.True(engine.SkipCurrent());
        Assert.Equal(ItemState.Skipped, a.State);
        Assert.Equal(ItemState.Pending, b.State);

        engine.SetPaused(false);
        Esperar(engine);

        Assert.Equal(ItemState.Skipped, a.State);
        Assert.Equal(ItemState.Completed, b.State);
        Assert.Equal(ItemState.Completed, c.State);
        Assert.False(File.Exists(Path.Combine(_destino, "a.bin")));
    }

    [Fact]
    public void VolverALaCola_DevuelveSinCopiarAPendienteYNoTocaLoCopiado()
    {
        var copiado = Archivo("ok.bin", 10, ItemState.Completed);
        var saltado = Archivo("salto.bin", 10, ItemState.Skipped);
        var cancelado = Archivo("parado.bin", 10, ItemState.Cancelled);
        var fallido = Archivo("error.bin", 10, ItemState.Failed);

        var devueltos = MainForm.ReopenUncopied(new[] { copiado, saltado, cancelado, fallido });

        Assert.Equal(3, devueltos.Count);
        Assert.Equal(ItemState.Completed, copiado.State);
        Assert.Equal(ItemState.Pending, saltado.State);
        Assert.Equal(ItemState.Pending, cancelado.State);
        Assert.Equal(ItemState.Pending, fallido.State);
    }
}
