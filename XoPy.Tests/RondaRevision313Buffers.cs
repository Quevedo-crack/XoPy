using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 16: WriteFileAsync devuelve SIEMPRE los búferes alquilados, también si falla el
/// segundo alquiler o si la copia se cancela a mitad. Usa las costuras CopyEngine.RentBuffer/ReturnBuffer.
/// Tamaños de búfer poco habituales (marcas) para no interferir con otras pruebas que corren a la vez.
/// </summary>
[Collection("buffers-313")]
public sealed class RondaRevision313Buffers : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-r313-buf-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly Func<int, byte[]> _alquilarOriginal = CopyEngine.RentBuffer;
    private readonly Action<byte[]> _devolverOriginal = CopyEngine.ReturnBuffer;

    public RondaRevision313Buffers() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        CopyEngine.RentBuffer = _alquilarOriginal;
        CopyEngine.ReturnBuffer = _devolverOriginal;
        try { Directory.Delete(_root, true); } catch { }
    }

    private sealed class Registro
    {
        public readonly ConcurrentBag<byte[]> Alquilados = new();
        public readonly ConcurrentBag<byte[]> Devueltos = new();
    }

    /// <summary>Instala los hooks: solo cuentan los alquileres del tamaño «marca»; el resto pasa al pool normal.</summary>
    private static void Instalar(int marca, Registro reg, Action<int>? alLlegarAlAlquiler)
    {
        var llamadas = 0;
        CopyEngine.RentBuffer = tamano =>
        {
            if (tamano != marca) return ArrayPool<byte>.Shared.Rent(tamano);
            var orden = Interlocked.Increment(ref llamadas);
            alLlegarAlAlquiler?.Invoke(orden);
            var b = ArrayPool<byte>.Shared.Rent(tamano);
            reg.Alquilados.Add(b);
            return b;
        };
        CopyEngine.ReturnBuffer = b =>
        {
            if (reg.Alquilados.Contains(b)) reg.Devueltos.Add(b);
            ArrayPool<byte>.Shared.Return(b);
        };
    }

    private TransferItem Elemento(string origen, long tamano) => new()
    {
        Kind = ItemKind.File,
        Operation = OperationType.Copy,
        RequestedOperation = OperationType.Copy,
        SourcePath = origen,
        RelativePath = Path.GetFileName(origen),
        SizeBytes = tamano,
        State = ItemState.Pending,
    };

    private EngineOptions Opciones(string destino, int tamanoBuffer) => new()
    {
        Destination = destino,
        Destinations = new List<string> { destino },
        Conflict = ConflictPolicy.Overwrite,
        OnError = ErrorPolicy.Skip,
        Parallelism = 1,
        PreserveTimestamps = false,
        Engine = CopyEngineKind.Managed,
        UseRecycleBin = false,
        BufferSize = tamanoBuffer,
    };

    private static void Esperar(CopyEngine engine)
    {
        var limite = DateTime.UtcNow.AddSeconds(60);
        while (engine.IsRunning && DateTime.UtcNow < limite) Thread.Sleep(20);
    }

    [Fact]
    public void SegundoAlquilerFallido_DevuelveElPrimerBuffer()
    {
        const int marca = 200003;               // = tamaño del búfer de la copia (el archivo es más pequeño que el búfer)
        var reg = new Registro();
        var fallo = 0;
        // Solo el SEGUNDO alquiler falla (un reintento del motor pediría de nuevo y tendría éxito).
        Instalar(marca, reg, orden =>
        {
            if (orden != 2) return;
            Interlocked.Increment(ref fallo);
            throw new OutOfMemoryException("prueba: segundo alquiler");
        });

        var origen = Path.Combine(_root, "origen.bin");
        File.WriteAllBytes(origen, new byte[marca]);
        var destino = Path.Combine(_root, "destino");
        Directory.CreateDirectory(destino);
        var item = Elemento(origen, marca);

        var engine = new CopyEngine();
        Assert.True(engine.Start(new[] { item }, Opciones(destino, 1024 * 1024)));
        Esperar(engine);

        Assert.Equal(1, Volatile.Read(ref fallo));
        Assert.NotEqual(ItemState.Completed, item.State);
        Assert.True(reg.Alquilados.Count >= 1, "No se alquiló el primer búfer.");
        Assert.Equal(reg.Alquilados.Count, reg.Devueltos.Count);
        foreach (var b in reg.Alquilados) Assert.Contains(b, reg.Devueltos);
    }

    [Fact]
    public void CancelacionAMitadDeCopia_DevuelveTodosLosBuffers()
    {
        const int tamanoBuffer = 2_000_003;     // marca única
        var reg = new Registro();
        CopyEngine? engine = null;
        // Al segundo alquiler (ya hay un búfer en uso) se cancela la copia: el bucle no debe dejar búferes fuera del pool.
        Instalar(tamanoBuffer, reg, orden => { if (orden == 2) engine?.Cancel(); });

        var origen = Path.Combine(_root, "grande.bin");
        File.WriteAllBytes(origen, new byte[tamanoBuffer * 3]);
        var destino = Path.Combine(_root, "destino2");
        Directory.CreateDirectory(destino);
        var item = Elemento(origen, tamanoBuffer * 3);

        engine = new CopyEngine();
        Assert.True(engine.Start(new[] { item }, Opciones(destino, tamanoBuffer)));
        Esperar(engine);

        Assert.True(reg.Alquilados.Count >= 1, "La copia no alquiló búferes de la marca: la costura no se usó.");
        Assert.Equal(reg.Alquilados.Count, reg.Devueltos.Count);
        foreach (var b in reg.Alquilados) Assert.Contains(b, reg.Devueltos);
        Assert.NotEqual(ItemState.Completed, item.State);
    }
}
