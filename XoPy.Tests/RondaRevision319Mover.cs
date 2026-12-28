using System.Security.Cryptography;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.9 (mover en el mismo volumen): una CARPETA COMPLETA se mueve con el movimiento nativo de Windows,
/// de una sola vez, y sus hijos no se procesan por separado. Comprobado con contenido y hashes.
/// </summary>
public sealed class RondaRevision319Mover : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-mover-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision319Mover()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private static TransferItem Movimiento(ItemKind tipo, string origen, string destino, long tamano = 0) => new()
    {
        Kind = tipo,
        SourcePath = origen,
        DestinationPath = destino,
        SizeBytes = tamano,
        Operation = OperationType.Move,
        RequestedOperation = OperationType.Move,
        State = ItemState.Pending,
    };

    private static string Hash(string ruta)
    {
        using var sha = SHA256.Create();
        using var flujo = File.OpenRead(ruta);
        return Convert.ToHexString(sha.ComputeHash(flujo));
    }

    [Fact]
    public void CarpetaCompleta_SeMueveEntera_ConContenidoYHashesIguales()
    {
        var origen = Path.Combine(_root, "origen", "proyecto");
        var destinoPadre = Path.Combine(_root, "destino");
        var destino = Path.Combine(destinoPadre, "proyecto");
        Directory.CreateDirectory(Path.Combine(origen, "sub"));
        Directory.CreateDirectory(destinoPadre);
        File.WriteAllBytes(Path.Combine(origen, "raiz.bin"), Enumerable.Range(0, 70_000).Select(i => (byte)(i * 7)).ToArray());
        File.WriteAllBytes(Path.Combine(origen, "sub", "anidado.bin"), Enumerable.Range(0, 9_000).Select(i => (byte)(i * 3)).ToArray());
        var hashRaiz = Hash(Path.Combine(origen, "raiz.bin"));
        var hashAnidado = Hash(Path.Combine(origen, "sub", "anidado.bin"));

        var carpeta = Movimiento(ItemKind.DirectoryEntry, origen, destino);
        var hijos = new List<TransferItem>
        {
            carpeta,
            Movimiento(ItemKind.File, Path.Combine(origen, "raiz.bin"), Path.Combine(destino, "raiz.bin"), 70_000),
            Movimiento(ItemKind.File, Path.Combine(origen, "sub", "anidado.bin"), Path.Combine(destino, "sub", "anidado.bin"), 9_000),
        };

        var resto = MoverConWindows.MoverEnElMismoDisco(hijos, IntPtr.Zero, out var movidos);

        // Nada se queda para el motor: la carpeta y sus hijos los ha movido Windows.
        Assert.Empty(resto);
        Assert.False(Directory.Exists(origen));
        Assert.Equal(hashRaiz, Hash(Path.Combine(destino, "raiz.bin")));
        Assert.Equal(hashAnidado, Hash(Path.Combine(destino, "sub", "anidado.bin")));
        Assert.True(movidos >= 1);
        Assert.All(hijos, item => Assert.Equal(ItemState.Completed, item.State));
    }

    [Fact]
    public void CarpetaDentroDeSiMisma_NoSeMueve()
    {
        var origen = Path.Combine(_root, "a");
        Directory.CreateDirectory(origen);
        File.WriteAllText(Path.Combine(origen, "x.txt"), "x");
        var destino = Path.Combine(origen, "dentro", "a");
        var carpeta = Movimiento(ItemKind.DirectoryEntry, origen, destino);

        Assert.False(MoverConWindows.ArbolMovibleEntero(carpeta, new List<TransferItem> { carpeta }));
        Assert.True(Directory.Exists(origen));
    }

    [Fact]
    public void HijoQueNoEsMover_ImpideMoverElArbolEntero()
    {
        var origen = Path.Combine(_root, "o", "c");
        var destino = Path.Combine(_root, "d", "c");
        Directory.CreateDirectory(origen);
        File.WriteAllText(Path.Combine(origen, "x.txt"), "x");
        var carpeta = Movimiento(ItemKind.DirectoryEntry, origen, destino);
        var hijo = Movimiento(ItemKind.File, Path.Combine(origen, "x.txt"), Path.Combine(destino, "x.txt"), 1);
        hijo.RequestedOperation = OperationType.Copy;

        Assert.False(MoverConWindows.ArbolMovibleEntero(carpeta, new List<TransferItem> { carpeta, hijo }));
    }

    [Fact]
    public void HijoConOtroDestino_ImpideMoverElArbolEntero()
    {
        var origen = Path.Combine(_root, "o2", "c");
        var destino = Path.Combine(_root, "d2", "c");
        Directory.CreateDirectory(origen);
        File.WriteAllText(Path.Combine(origen, "x.txt"), "x");
        var carpeta = Movimiento(ItemKind.DirectoryEntry, origen, destino);
        var hijo = Movimiento(ItemKind.File, Path.Combine(origen, "x.txt"), Path.Combine(_root, "otro", "x.txt"), 1);

        Assert.False(MoverConWindows.ArbolMovibleEntero(carpeta, new List<TransferItem> { carpeta, hijo }));
    }
}
