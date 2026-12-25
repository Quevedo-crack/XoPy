using System;
using System.IO;
using System.Linq;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.5 / 3.1.6: mover dentro del mismo disco lo hace el sistema de Windows (SHFileOperation), no XoPy.
/// Las pruebas que MUEVEN de verdad usan solo casos sin conflicto: con un nombre ocupado Windows abre su
/// cuadro de confirmación y una prueba automática se quedaría esperando. Los conflictos se comprueban con
/// la clasificación (<see cref="MoverConWindows.EsCandidato"/>), sin llamar al shell.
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

    private static TransferItem Carpeta(string origen, string destino) => new()
    {
        Kind = ItemKind.DirectoryEntry,
        SourcePath = origen,
        DestinationPath = destino,
        RelativePath = Path.GetFileName(origen),
        Operation = OperationType.Move,
        RequestedOperation = OperationType.Move,
        State = ItemState.Pending,
    };

    private static string Raiz() => Path.Combine(Path.GetTempPath(), "xopy-315-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void MismoDisco_LoMueveWindowsYNoQuedaParaElMotor()
    {
        var raiz = Raiz();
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
    public void NombreOcupado_SeDelegaAWindowsQueDecideElConflicto()
    {
        // 3.1.6: el nombre ocupado NO es motivo para quedarse en XoPy: Windows pregunta. Solo se comprueba la
        // clasificación; no se llama al shell (no debe abrir el cuadro en una prueba automática).
        var raiz = Raiz();
        try
        {
            var origen = Path.Combine(raiz, "origen");
            var destino = Path.Combine(raiz, "destino");
            Directory.CreateDirectory(origen);
            Directory.CreateDirectory(destino);
            var fuente = Path.Combine(origen, "a.bin");
            File.WriteAllBytes(fuente, new byte[10]);
            File.WriteAllBytes(Path.Combine(destino, "a.bin"), new byte[20]);
            var item = Elemento(fuente, Path.Combine(destino, "a.bin"));

            Assert.True(MoverConWindows.EsCandidato(item, out var carpeta));
            Assert.Equal(destino, carpeta);
            Assert.True(File.Exists(fuente), "clasificar no debe tocar el origen");
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }

    [Fact]
    public void DestinoEsCarpetaExistente_NoSeDelegaYLoDecideXoPy()
    {
        // La fusión carpeta a carpeta la decide XoPy: si el destino ya es una carpeta, no va al shell.
        var raiz = Raiz();
        try
        {
            var origen = Path.Combine(raiz, "origen");
            Directory.CreateDirectory(origen);
            Directory.CreateDirectory(Path.Combine(raiz, "destino", "a.bin"));
            var fuente = Path.Combine(origen, "a.bin");
            File.WriteAllBytes(fuente, new byte[10]);
            var item = Elemento(fuente, Path.Combine(raiz, "destino", "a.bin"));

            Assert.False(MoverConWindows.EsCandidato(item, out _));
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }

    [Fact]
    public void CarpetaVaciaEnElMismoDisco_LaMueveWindows()
    {
        // 3.1.6: las carpetas vacías también las mueve Windows (antes pasaban al motor).
        var raiz = Raiz();
        try
        {
            var origen = Path.Combine(raiz, "origen", "Vacia");
            var destino = Path.Combine(raiz, "destino", "Vacia");
            Directory.CreateDirectory(origen);
            Directory.CreateDirectory(Path.Combine(raiz, "destino"));
            var item = Carpeta(origen, destino);

            var resto = MoverConWindows.MoverEnElMismoDisco(new[] { item }, IntPtr.Zero, out var movidos);

            Assert.Equal(1, movidos);
            Assert.Empty(resto);
            Assert.False(Directory.Exists(origen), "la carpeta vacía de origen debe haber desaparecido");
            Assert.True(Directory.Exists(destino), "la carpeta vacía debe existir en el destino");
            Assert.Equal(ItemState.Completed, item.State);
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch { }
        }
    }

    [Fact]
    public void MismoDisco_CarpetaOrigenVaciaSeBorraTrasMoverConWindows()
    {
        var raiz = Raiz();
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
        var raiz = Raiz();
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
