using System.Security.Cryptography;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.2.0: la carpeta RAÍZ de una selección (ItemKind.Folder) se mueve entera con Windows aunque su destino
/// tenga subcarpetas que aún no existen. Antes se quedaba en el motor de XoPy por «otro volumen».
/// </summary>
public sealed class RondaRevision320Mover : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-mover320-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision320Mover() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private static string Hash(string ruta)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(ruta);
        return Convert.ToHexString(sha.ComputeHash(fs));
    }

    [Fact]
    public void RaizCarpeta_ConDestinoAnidadoInexistente_SeMueveEntera()
    {
        var origen = Path.Combine(_root, "origen", "fotos");
        var destino = Path.Combine(_root, "destino", "nuevo", "archivo", "fotos");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(Path.Combine(_root, "destino"));
        File.WriteAllBytes(Path.Combine(origen, "a.bin"), Enumerable.Range(0, 50_000).Select(i => (byte)(i * 5)).ToArray());
        var hash = Hash(Path.Combine(origen, "a.bin"));

        var raiz = new TransferItem
        {
            Kind = ItemKind.Folder,
            SourcePath = origen,
            DestinationPath = destino,
            Operation = OperationType.Move,
            RequestedOperation = OperationType.Move,
            State = ItemState.Pending,
        };
        var hijo = new TransferItem
        {
            Kind = ItemKind.File,
            SourcePath = Path.Combine(origen, "a.bin"),
            DestinationPath = Path.Combine(destino, "a.bin"),
            SizeBytes = 50_000,
            Operation = OperationType.Move,
            RequestedOperation = OperationType.Move,
            State = ItemState.Pending,
        };

        Assert.True(MoverConWindows.EsCandidato(raiz, out _));
        var resto = MoverConWindows.MoverEnElMismoDisco(new[] { raiz, hijo }, IntPtr.Zero, out _);

        Assert.Empty(resto);
        Assert.False(Directory.Exists(origen));
        Assert.Equal(hash, Hash(Path.Combine(destino, "a.bin")));
        Assert.Equal(ItemState.Completed, hijo.State);
    }

    [Fact]
    public void CarpetaDentroDeSiMisma_NoEsCandidata()
    {
        var origen = Path.Combine(_root, "proyecto");
        Directory.CreateDirectory(origen);
        var raiz = new TransferItem
        {
            Kind = ItemKind.Folder,
            SourcePath = origen,
            DestinationPath = Path.Combine(origen, "dentro", "proyecto"),
            Operation = OperationType.Move,
            RequestedOperation = OperationType.Move,
            State = ItemState.Pending,
        };
        Assert.False(MoverConWindows.EsCandidato(raiz, out _));
    }
}
