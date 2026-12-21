using System.IO;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 7: el renombrado rápido no pierde atributos ni en el origen ni en el destino previo
/// cuando el movimiento NO se hace. Pruebas de Windows (MoveFileExW real).
/// </summary>
public sealed class RondaRevision313Mover : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-r313-mover-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision313Mover() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private const FileAttributes Protegido = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System;

    [Fact]
    public void RenombradoFallido_DevuelveLosAtributosAlOrigen()
    {
        var origen = Path.Combine(_root, "origen.txt");
        File.WriteAllText(origen, "contenido");
        File.SetAttributes(origen, Protegido);
        var destino = Path.Combine(_root, "destino.txt");

        // Bloqueo SIN FileShare.Delete: MoveFileExW falla y el movimiento NO se hace.
        using (new FileStream(origen, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(CopyEngine.TryFastMove(origen, destino, out var aviso));
            Assert.Null(aviso);
        }

        Assert.True(File.Exists(origen), "El origen no debe desaparecer si el renombrado falla.");
        Assert.False(File.Exists(destino));
        Assert.Equal(Protegido, File.GetAttributes(origen) & Protegido);
    }

    [Fact]
    public void RenombradoFallido_DevuelveLosAtributosAlDestinoPrevio()
    {
        // El destino ya existe con solo lectura y oculto. Si el renombrado NO se hace, sigue igual que antes.
        var origen = Path.Combine(_root, "origen2.txt");
        File.WriteAllText(origen, "nuevo");
        var destino = Path.Combine(_root, "destino2.txt");
        File.WriteAllText(destino, "previo");
        File.SetAttributes(destino, FileAttributes.ReadOnly | FileAttributes.Hidden);

        using (new FileStream(origen, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(CopyEngine.TryFastMove(origen, destino, out _));
        }

        Assert.Equal("previo", File.ReadAllText(destino));
        var atributos = File.GetAttributes(destino);
        Assert.True((atributos & FileAttributes.ReadOnly) != 0, "El destino previo perdió «solo lectura».");
        Assert.True((atributos & FileAttributes.Hidden) != 0, "El destino previo perdió «oculto».");
    }

    [Fact]
    public void RenombradoCorrecto_DevuelveLosAtributosYNoDejaAviso()
    {
        var origen = Path.Combine(_root, "origen3.txt");
        File.WriteAllText(origen, "contenido");
        File.SetAttributes(origen, Protegido);
        var destino = Path.Combine(_root, "destino3.txt");

        Assert.True(CopyEngine.TryFastMove(origen, destino, out var aviso));
        Assert.Null(aviso);
        Assert.False(File.Exists(origen));
        Assert.Equal(Protegido, File.GetAttributes(destino) & Protegido);
    }
}
