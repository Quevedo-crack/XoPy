using System.IO;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// Pruebas de regresión de la revisión 3.1.2 (informe sobre 3.1.1, main 1dfe59a).
/// Cada caso debe FALLAR con el código de 3.1.1 y PASAR con el de 3.1.2.
/// </summary>
public sealed class RondaRevision312 : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-r312-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision312()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            // Los archivos de prueba pueden quedar en solo lectura: se quita antes de borrar la carpeta.
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
            }
            Directory.Delete(_root, true);
        }
        catch { }
    }

    [Fact]
    public void Mover_SoloLectura_SinRenombradoRapido_BorraElOriginal()
    {
        // P0 (1). Dos destinos: el renombrado rápido NO se usa (solo vale con un destino), así que la
        // copia pasa por ApplyMetadata (copia «solo lectura» al destino) y por el vaciado a disco.
        // Con 3.1.1 el vaciado abría el destino de solo lectura, fallaba y el original no se borraba.
        var origen = Path.Combine(_root, "origen");
        var uno = Path.Combine(_root, "destino-1");
        var dos = Path.Combine(_root, "destino-2");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(uno);
        Directory.CreateDirectory(dos);
        var archivo = Path.Combine(origen, "solo-lectura.bin");
        var contenido = new byte[64 * 1024];
        new Random(7).NextBytes(contenido);
        File.WriteAllBytes(archivo, contenido);
        File.SetAttributes(archivo, FileAttributes.ReadOnly);

        var item = new TransferItem
        {
            Kind = ItemKind.File,
            Operation = OperationType.Move,
            RequestedOperation = OperationType.Move,
            SourcePath = archivo,
            RelativePath = "solo-lectura.bin",
            SizeBytes = contenido.Length,
            State = ItemState.Pending,
        };
        var options = new EngineOptions
        {
            Destination = uno,
            Destinations = new List<string> { uno, dos },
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

        var detalle = $"estado={item.State}, error=\"{item.Error}\"";
        Assert.Equal(ItemState.Completed, item.State);
        Assert.False(File.Exists(archivo), "El original de solo lectura debe borrarse al mover. " + detalle);
        Assert.Equal(contenido, File.ReadAllBytes(Path.Combine(uno, "solo-lectura.bin")));
        Assert.Equal(contenido, File.ReadAllBytes(Path.Combine(dos, "solo-lectura.bin")));
    }

    [Fact]
    public void RenombradoRapido_DevuelveLosAtributosAlDestino()
    {
        // P0 (1b). TryFastMove quitaba «solo lectura» al origen y no lo restauraba en el destino.
        var origen = Path.Combine(_root, "rapido");
        Directory.CreateDirectory(origen);
        var archivo = Path.Combine(origen, "protegido.txt");
        File.WriteAllText(archivo, "contenido");
        // AUDITORÍA 3.1.3 (P1 7): ReadOnly, Hidden y System deben volver al destino.
        File.SetAttributes(archivo, FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System);

        var item = new TransferItem
        {
            Kind = ItemKind.File,
            Operation = OperationType.Move,
            RequestedOperation = OperationType.Move,
            SourcePath = archivo,
            RelativePath = "protegido.txt",
            SizeBytes = 9,
            State = ItemState.Pending,
        };
        var destino = Path.Combine(_root, "rapido-destino");
        Directory.CreateDirectory(destino);
        var options = new EngineOptions
        {
            Destination = destino,
            Destinations = new List<string> { destino },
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

        var movido = Path.Combine(destino, "protegido.txt");
        Assert.False(File.Exists(archivo));
        Assert.True(File.Exists(movido));
        var atributos = File.GetAttributes(movido);
        Assert.True((atributos & FileAttributes.ReadOnly) != 0, "El renombrado debe devolver «solo lectura» al destino.");
        Assert.True((atributos & FileAttributes.Hidden) != 0, "El renombrado debe devolver «oculto» al destino.");
        Assert.True((atributos & FileAttributes.System) != 0, "El renombrado debe devolver «sistema» al destino.");
    }
}
