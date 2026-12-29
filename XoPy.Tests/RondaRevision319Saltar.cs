using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.9 (Saltar): con un motor REAL, «Saltar» omite UN solo archivo, el que está abierto y se ve en la cabecera,
/// y los demás se copian. Antes marcaba todos los que estaban abiertos.
/// </summary>
public sealed class RondaRevision319Saltar : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-saltar-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision319Saltar()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void Saltar_OmiteSoloElArchivoMostrado_YLosDemasSeCopian()
    {
        var origen = Path.Combine(_root, "origen");
        var destino = Path.Combine(_root, "destino");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(destino);

        // Uno grande (para que esté abierto el tiempo suficiente) y dos pequeños.
        var items = new List<TransferItem>();
        foreach (var (nombre, tamano) in new[] { ("grande.bin", 128 * 1024 * 1024), ("uno.bin", 4096), ("dos.bin", 4096) })
        {
            var ruta = Path.Combine(origen, nombre);
            File.WriteAllBytes(ruta, new byte[tamano]);
            items.Add(new TransferItem
            {
                Kind = ItemKind.File,
                Operation = OperationType.Copy,
                SourcePath = ruta,
                RelativePath = nombre,
                SizeBytes = tamano,
                State = ItemState.Pending,
            });
        }

        var options = new EngineOptions
        {
            Destination = destino,
            Conflict = ConflictPolicy.Overwrite,
            OnError = ErrorPolicy.Skip,
            Parallelism = 1,
            PreserveTimestamps = false,
            Engine = CopyEngineKind.Managed,
            UseRecycleBin = false,
        };

        var engine = new CopyEngine();
        Assert.True(engine.Start(items, options));

        // Esperar a que un archivo esté abierto (Running) y tomar ESE como el que muestra la cabecera.
        TransferItem? mostrado = null;
        var limite = DateTime.UtcNow.AddSeconds(30);
        while (mostrado is null && DateTime.UtcNow < limite)
        {
            mostrado = items.FirstOrDefault(item => item.State == ItemState.Running);
            if (mostrado is null) Thread.Sleep(5);
        }
        Assert.NotNull(mostrado);

        Assert.True(engine.SkipCurrent(mostrado!.Id));

        limite = DateTime.UtcNow.AddSeconds(60);
        while (engine.IsRunning && DateTime.UtcNow < limite) Thread.Sleep(20);
        Assert.False(engine.IsRunning);

        var saltados = items.Where(item => item.State == ItemState.Skipped).ToList();
        Assert.Single(saltados);
        Assert.Equal(mostrado.Id, saltados[0].Id);

        // Los demás se copiaron de verdad, con el mismo contenido.
        foreach (var item in items.Where(item => item.Id != mostrado.Id))
        {
            Assert.Equal(ItemState.Completed, item.State);
            var copia = Path.Combine(destino, item.RelativePath);
            Assert.True(File.Exists(copia), copia);
            Assert.Equal(item.SizeBytes, new FileInfo(copia).Length);
        }
    }
}
