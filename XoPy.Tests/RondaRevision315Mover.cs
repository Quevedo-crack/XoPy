using System;
using System.IO;
using System.Linq;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.5: mover dentro del mismo disco lo hace el sistema de Windows (SHFileOperation), no XoPy.
/// Son pruebas FUNCIONALES reales: mueven archivos de verdad en una carpeta temporal del mismo volumen.
/// </summary>
public sealed class RondaRevision315Mover
{
    private static TransferItem Elemento(string origen, string destino) => new()
    {
        Name = Path.GetFileName(origen),
        Kind = ItemKind.File,
        SourcePath = origen,
        DestinationPath = destino,
        RelativePath = Path.GetFileName(origen),
        Operation = OperationType.Move,
        RequestedOperation = OperationType.Move,
        State = ItemState.Pending,
        SizeBytes = new FileInfo(origen).Length
    };

    [Fact]
    public void MismoDisco_LoMueveWindowsYNoQuedaParaElMotor()
    {
        var raiz = Path.Combine(Path.GetTempPath(), "xopy-315-" + Guid.NewGuid().ToString("N"));
        try
        {
            var origen = Path.Combine(raiz, "origen");
            var destino = Path.Combine(raiz, "destino");
            Directory.CreateDirectory(origen);
            var fuente = Path.Combine(origen, "a.bin");
            File.WriteAllText(fuente, "contenido");
            var item = Elemento(fuente, Path.Combine(destino, "a.bin"));

            var resto = MoverConWindows.MoverEnElMismoDisco(new[] { item }, IntPtr.Zero, out var movidos);

            Assert.Equal(1, movidos);
            Assert.Empty(resto);
            Assert.False(File.Exists(fuente), "el origen debe haber desaparecido");
            Assert.Equal("contenido", File.ReadAllText(Path.Combine(destino, "a.bin")));
            Assert.Equal(ItemState.Completed, item.State);
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }

    [Fact]
    public void NombreOcupado_NoSeDelegaYSigueElFlujoDeXoPy()
    {
        var raiz = Path.Combine(Path.GetTempPath(), "xopy-315-" + Guid.NewGuid().ToString("N"));
        try
        {
            var origen = Path.Combine(raiz, "origen");
            var destino = Path.Combine(raiz, "destino");
            Directory.CreateDirectory(origen);
            Directory.CreateDirectory(destino);
            var fuente = Path.Combine(origen, "a.bin");
            File.WriteAllText(fuente, "nuevo");
            File.WriteAllText(Path.Combine(destino, "a.bin"), "viejo");
            var item = Elemento(fuente, Path.Combine(destino, "a.bin"));

            var resto = MoverConWindows.MoverEnElMismoDisco(new[] { item }, IntPtr.Zero, out var movidos);

            // Un choque de nombres lo decide la política de conflictos de XoPy: aquí no se toca nada.
            Assert.Equal(0, movidos);
            Assert.Single(resto);
            Assert.True(File.Exists(fuente), "el origen no debe moverse");
            Assert.Equal("viejo", File.ReadAllText(Path.Combine(destino, "a.bin")));
            Assert.Equal(ItemState.Pending, item.State);
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }

    [Fact]
    public void MismoDisco_CarpetaOrigenVaciaSeBorraTrasMoverConWindows()
    {
        var raiz = Path.Combine(Path.GetTempPath(), "xopy-315-" + Guid.NewGuid().ToString("N"));
        try
        {
            var origen = Path.Combine(raiz, "origen", "Carpeta");
            var destino = Path.Combine(raiz, "destino", "Carpeta");
            Directory.CreateDirectory(Path.Combine(origen, "sub"));
            var fuente = Path.Combine(origen, "sub", "a.bin");
            File.WriteAllText(fuente, "contenido");
            var archivo = Elemento(fuente, Path.Combine(destino, "sub", "a.bin"));
            var carpeta = new TransferItem
            {
                Kind = ItemKind.Folder,
                SourcePath = origen,
                DestinationPath = string.Empty,
                Operation = OperationType.Move,
                RequestedOperation = OperationType.Move,
            };

            var resto = MoverConWindows.MoverEnElMismoDisco(new[] { archivo }, IntPtr.Zero, out var movidos);
            Assert.Equal(1, movidos);
            Assert.Empty(resto);
            Assert.True(Directory.Exists(origen), "antes de limpiar, la carpeta origen sigue (vacía)");

            MoverConWindows.LimpiarCarpetasOrigen(new[] { carpeta });

            Assert.False(Directory.Exists(origen), "la carpeta origen vacía debe borrarse");
            Assert.Equal("contenido", File.ReadAllText(Path.Combine(destino, "sub", "a.bin")));
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }

    [Fact]
    public void MismoDisco_CarpetaConUnArchivoNoMovidoNoSeTocaTrasLimpiar()
    {
        var raiz = Path.Combine(Path.GetTempPath(), "xopy-315-" + Guid.NewGuid().ToString("N"));
        try
        {
            var origen = Path.Combine(raiz, "origen", "Carpeta");
            var destino = Path.Combine(raiz, "destino", "Carpeta");
            Directory.CreateDirectory(origen);
            var movido = Path.Combine(origen, "a.bin");
            var pendiente = Path.Combine(origen, "b.bin");
            File.WriteAllText(movido, "uno");
            File.WriteAllText(pendiente, "dos");
            var archivo = Elemento(movido, Path.Combine(destino, "a.bin"));
            var carpeta = new TransferItem
            {
                Kind = ItemKind.Folder,
                SourcePath = origen,
                DestinationPath = string.Empty,
                Operation = OperationType.Move,
                RequestedOperation = OperationType.Move,
            };

            MoverConWindows.MoverEnElMismoDisco(new[] { archivo }, IntPtr.Zero, out _);
            MoverConWindows.LimpiarCarpetasOrigen(new[] { carpeta });

            Assert.True(File.Exists(pendiente), "lo que no se movió debe seguir en su origen");
            Assert.True(Directory.Exists(origen), "la carpeta con contenido no se borra");
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }
}
