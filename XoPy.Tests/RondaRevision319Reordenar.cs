using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.9 (reordenar en pausa): con la copia en pausa, reordenar la lista reordena también lo que el motor copiará
/// después. Lo que está abierto no se toca. Al reanudar, se copian todos y cada uno una sola vez.
/// </summary>
public sealed class RondaRevision319Reordenar : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-reord-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision319Reordenar()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void ReordenarEnPausa_DejaLaCopiaEnElOrdenPedido_YCopiaTodoUnaVez()
    {
        var origen = Path.Combine(_root, "origen");
        var destino = Path.Combine(_root, "destino");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(destino);

        var nombres = new[] { ("grande.bin", 128 * 1024 * 1024), ("b.bin", 4096), ("c.bin", 4096), ("d.bin", 4096) };
        var items = new List<TransferItem>();
        foreach (var (nombre, tamano) in nombres)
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

        // Esperar a que el primero (grande) esté abierto, y pausar.
        var limite = DateTime.UtcNow.AddSeconds(30);
        while (items[0].State != ItemState.Running && DateTime.UtcNow < limite) Thread.Sleep(5);
        engine.SetPaused(true);

        // Pendientes en el orden pedido por la lista: d, c, b (el grande ya está abierto y no se mueve).
        var pedido = new List<TransferItem> { items[0], items[3], items[2], items[1] };
        engine.Reorder(pedido);

        var pendientes = engine.PendingSnapshot().Select(item => item.Id).ToList();
        Assert.Equal(new[] { items[3].Id, items[2].Id, items[1].Id }, pendientes);

        engine.SetPaused(false);
        limite = DateTime.UtcNow.AddSeconds(90);
        while (engine.IsRunning && DateTime.UtcNow < limite) Thread.Sleep(20);
        Assert.False(engine.IsRunning);

        foreach (var (nombre, tamano) in nombres)
        {
            var copia = Path.Combine(destino, nombre);
            Assert.True(File.Exists(copia), copia);
            Assert.Equal(tamano, new FileInfo(copia).Length);
        }
        Assert.All(items, item => Assert.Equal(ItemState.Completed, item.State));
    }
}
