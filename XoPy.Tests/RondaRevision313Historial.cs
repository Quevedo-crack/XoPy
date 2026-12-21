using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 9: «Tal como quedó» valida CADA elemento. Lo finalizado conserva su estado; un pendiente
/// con origen vuelve a la cola; un pendiente sin origen (borrado o renombrado) queda como «no disponible» con error.
/// Las carpetas homónimas no se funden.
/// </summary>
public sealed class RondaRevision313Historial : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), "xopy-r313-hist-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision313Historial() => Directory.CreateDirectory(_raiz);

    public void Dispose()
    {
        try { Directory.Delete(_raiz, true); } catch { }
    }

    private HistoryItem Registro(ItemKind kind, ItemState estado, string origen, Guid? padre = null, string destino = "", string? error = null) => new()
    {
        Id = Guid.NewGuid(),
        ParentId = padre,
        Kind = kind,
        Name = Path.GetFileName(origen),
        SourcePath = origen,
        RelativePath = Path.GetFileName(origen),
        DestinationPath = destino,
        DestinationRoot = @"D:\destino",
        Operation = OperationType.Copy,
        SizeBytes = 10,
        State = estado,
        Error = error,
    };

    private string Archivo(string nombre)
    {
        var ruta = Path.Combine(_raiz, nombre);
        File.WriteAllText(ruta, "contenido");
        return ruta;
    }

    [Fact]
    public void Finalizado_ConservaEstadoAunqueSuOrigenHayaDesaparecido()
    {
        var desaparecido = Path.Combine(_raiz, "ya-no-esta.txt");
        var registros = new List<HistoryItem> { Registro(ItemKind.File, ItemState.Completed, desaparecido, destino: @"D:\destino\ya-no-esta.txt") };

        var montados = new List<TransferItem>();
        HistoryRestore.RestoreItemsExactly(montados, registros);

        Assert.Single(montados);
        Assert.Equal(ItemState.Completed, montados[0].State);
        Assert.Null(montados[0].Error);
        Assert.Equal(10L, montados[0].TransferredBytes);
    }

    [Fact]
    public void Pendiente_ConOrigenExistente_VuelveALaCola()
    {
        var existe = Archivo("pendiente.txt");
        var registros = new List<HistoryItem> { Registro(ItemKind.File, ItemState.Pending, existe, destino: @"D:\destino\pendiente.txt") };

        var montados = new List<TransferItem>();
        HistoryRestore.RestoreItemsExactly(montados, registros);

        Assert.Equal(ItemState.Pending, montados[0].State);
        Assert.Null(montados[0].Error);
        Assert.Equal(0L, montados[0].TransferredBytes);
    }

    [Fact]
    public void Pendiente_CuyoArchivoFueBorrado_QuedaNoDisponibleConError()
    {
        var borrado = Path.Combine(_raiz, "borrado.txt");
        var registros = new List<HistoryItem> { Registro(ItemKind.File, ItemState.Pending, borrado) };

        var montados = new List<TransferItem>();
        HistoryRestore.RestoreItemsExactly(montados, registros);

        Assert.Equal(ItemState.Failed, montados[0].State);
        Assert.Equal(HistoryRestore.OrigenNoDisponible, montados[0].Error);
    }

    [Fact]
    public void Pendiente_CuyoArchivoFueRenombrado_QuedaNoDisponibleConError()
    {
        // El origen guardado era «antes.txt»; el usuario lo renombró a «despues.txt».
        Archivo("despues.txt");
        var antes = Path.Combine(_raiz, "antes.txt");
        var registros = new List<HistoryItem> { Registro(ItemKind.File, ItemState.Pending, antes) };

        var montados = new List<TransferItem>();
        HistoryRestore.RestoreItemsExactly(montados, registros);

        Assert.Equal(ItemState.Failed, montados[0].State);
        Assert.Contains("no disponible", montados[0].Error ?? string.Empty);
    }

    [Fact]
    public void Validacion_EsPorElemento_NoAfectaAlResto()
    {
        var existe = Archivo("bueno.txt");
        var borrado = Path.Combine(_raiz, "malo.txt");
        var registros = new List<HistoryItem>
        {
            Registro(ItemKind.File, ItemState.Completed, Path.Combine(_raiz, "hecho.txt")),
            Registro(ItemKind.File, ItemState.Pending, existe),
            Registro(ItemKind.File, ItemState.Pending, borrado),
            Registro(ItemKind.File, ItemState.Cancelled, borrado, error: "cancelado antes"),
        };

        var montados = new List<TransferItem>();
        HistoryRestore.RestoreItemsExactly(montados, registros);

        Assert.Equal(4, montados.Count);
        Assert.Equal(ItemState.Completed, montados[0].State);
        Assert.Equal(ItemState.Pending, montados[1].State);
        Assert.Equal(ItemState.Failed, montados[2].State);
        // Un cancelado conserva su estado: no es un pendiente, no se comprueba su origen.
        Assert.Equal(ItemState.Cancelled, montados[3].State);
        Assert.Equal("cancelado antes", montados[3].Error);
    }

    [Fact]
    public void CarpetasHomonimas_NoSeFunden()
    {
        // Dos carpetas «Fotos» en destinos distintos, cada una con su archivo.
        var carpetaA = Path.Combine(_raiz, "A", "Fotos");
        var carpetaB = Path.Combine(_raiz, "B", "Fotos");
        Directory.CreateDirectory(carpetaA);
        Directory.CreateDirectory(carpetaB);
        File.WriteAllText(Path.Combine(carpetaA, "a.jpg"), "a");
        File.WriteAllText(Path.Combine(carpetaB, "b.jpg"), "b");

        var fotosA = Registro(ItemKind.Folder, ItemState.Pending, carpetaA, destino: @"D:\A\Fotos");
        var fotosB = Registro(ItemKind.Folder, ItemState.Pending, carpetaB, destino: @"D:\B\Fotos");
        var hijoA = Registro(ItemKind.File, ItemState.Pending, Path.Combine(carpetaA, "a.jpg"), fotosA.Id, @"D:\A\Fotos\a.jpg");
        var hijoB = Registro(ItemKind.File, ItemState.Pending, Path.Combine(carpetaB, "b.jpg"), fotosB.Id, @"D:\B\Fotos\b.jpg");

        var montados = new List<TransferItem>();
        HistoryRestore.RestoreItemsExactly(montados, new[] { fotosA, fotosB, hijoA, hijoB });

        Assert.Equal(4, montados.Count);
        var carpetas = montados.Where(i => i.Kind == ItemKind.Folder).ToList();
        Assert.Equal(2, carpetas.Count);
        Assert.Equal(2, carpetas.Select(c => c.Id).Distinct().Count());
        var hijoDeA = montados.Single(i => i.SourcePath == hijoA.SourcePath);
        var hijoDeB = montados.Single(i => i.SourcePath == hijoB.SourcePath);
        Assert.Equal(carpetas.Single(c => c.DestinationPath == @"D:\A\Fotos").Id, hijoDeA.ParentId);
        Assert.Equal(carpetas.Single(c => c.DestinationPath == @"D:\B\Fotos").Id, hijoDeB.ParentId);
        Assert.Equal(@"D:\A\Fotos\a.jpg", hijoDeA.DestinationPath);
    }
}
