using System.IO;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Punto 4: mover dentro de la misma partición se delega en el copiador de Windows (sin motor).</summary>
public sealed class RondaRevision312Mover : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-r312-mover-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision312Mover() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void Mover_MismoVolumen_SeRenombraSinPasarPorElMotor()
    {
        var origen = Path.Combine(_root, "origen");
        var destino = Path.Combine(_root, "destino");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(destino);
        var ruta = Path.Combine(origen, "a.bin");
        File.WriteAllBytes(ruta, new byte[4096]);
        var item = new TransferItem
        {
            Kind = ItemKind.File,
            Operation = OperationType.Move,
            RequestedOperation = OperationType.Move,
            SourcePath = ruta,
            RelativePath = "a.bin",
            SizeBytes = 4096,
            State = ItemState.Pending,
        };

        var resto = CopyEngine.RenombrarDentroDelVolumen(new[] { item }, destino, out var renombrados);

        Assert.Equal(1, renombrados);
        Assert.Empty(resto);
        Assert.Equal(ItemState.Completed, item.State);
        Assert.False(File.Exists(ruta));
        Assert.True(File.Exists(Path.Combine(destino, "a.bin")));
    }

    [Fact]
    public void Mover_NombreOcupado_LoDecideElMotor()
    {
        // Si el nombre ya existe en el destino, NO se pisa aquí: la política de conflictos lo decide el motor.
        var origen = Path.Combine(_root, "origen");
        var destino = Path.Combine(_root, "destino");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(destino);
        var ruta = Path.Combine(origen, "a.bin");
        File.WriteAllBytes(ruta, new byte[10]);
        File.WriteAllBytes(Path.Combine(destino, "a.bin"), new byte[20]);
        var item = new TransferItem
        {
            Kind = ItemKind.File,
            Operation = OperationType.Move,
            RequestedOperation = OperationType.Move,
            SourcePath = ruta,
            RelativePath = "a.bin",
            SizeBytes = 10,
            State = ItemState.Pending,
        };

        var resto = CopyEngine.RenombrarDentroDelVolumen(new[] { item }, destino, out var renombrados);

        Assert.Equal(0, renombrados);
        Assert.Single(resto);
        Assert.True(File.Exists(ruta));
        Assert.Equal(20, new FileInfo(Path.Combine(destino, "a.bin")).Length);
    }
}
