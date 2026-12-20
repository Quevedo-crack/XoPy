using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Casos de FALLO del motor de copia, sin interfaz.</summary>
public sealed class MotorDeCopiaFallos : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-tests-" + Guid.NewGuid().ToString("N")[..8]);

    public MotorDeCopiaFallos()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void OmitirTrasError_CuentaComoErrorYLlevaMotivo()
    {
        var origen = Path.Combine(_root, "origen");
        Directory.CreateDirectory(origen);
        var archivo = Path.Combine(origen, "a.bin");
        File.WriteAllBytes(archivo, new byte[4096]);

        // Un ARCHIVO donde la copia necesita una CARPETA: el destino no se puede crear.
        var destino = Path.Combine(_root, "destino");
        Directory.CreateDirectory(destino);
        File.WriteAllText(Path.Combine(destino, "sub"), "bloquea la carpeta");

        var item = new TransferItem
        {
            Kind = ItemKind.File,
            Operation = OperationType.Copy,
            SourcePath = archivo,
            RelativePath = Path.Combine("sub", "a.bin"),
            SizeBytes = 4096,
            State = ItemState.Pending,
        };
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
        Assert.True(engine.Start(new[] { item }, options));
        var limite = DateTime.UtcNow.AddSeconds(60);
        while (engine.IsRunning && DateTime.UtcNow < limite) Thread.Sleep(20);

        var detalle = $"estado={item.State}, error=\"{item.Error}\", errores={engine.Errors}";
        Assert.True(item.State == ItemState.Failed, detalle);
        Assert.True((item.Error ?? string.Empty).StartsWith("Omitido tras error", StringComparison.Ordinal), detalle);
        Assert.True(engine.Errors == 1, detalle);
    }

    [Fact]
    public void Parada_LoQueNoEmpezoSigueEnCola()
    {
        // Antes, al detener, TODO lo pendiente pasaba a «Cancelado» (Sin copiar) y al devolver la lista
        // se perdía que estaba en cola. Con un solo hilo, como mucho UNO queda cancelado (el que estaba
        // copiando); el resto debe seguir Pendiente.
        var origen = Path.Combine(_root, "origen-parada");
        var destino = Path.Combine(_root, "destino-parada");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(destino);
        const int tamano = 8 * 1024 * 1024;
        var items = new List<TransferItem>();
        for (var i = 0; i < 5; i++)
        {
            var ruta = Path.Combine(origen, $"f{i}.bin");
            File.WriteAllBytes(ruta, new byte[tamano]);
            items.Add(new TransferItem
            {
                Kind = ItemKind.File,
                Operation = OperationType.Copy,
                SourcePath = ruta,
                RelativePath = $"f{i}.bin",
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
        engine.Cancel();
        var limite = DateTime.UtcNow.AddSeconds(60);
        while (engine.IsRunning && DateTime.UtcNow < limite) Thread.Sleep(20);

        var detalle = string.Join(", ", items.Select(item => item.State));
        Assert.False(engine.IsRunning, detalle);
        Assert.True(items.Count(item => item.State == ItemState.Cancelled) <= 1, detalle);
        Assert.True(items.Count(item => item.State == ItemState.Pending) >= 4, detalle);
    }
}
