using System;
using System.Collections.Generic;
using System.Linq;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.5 (reanudar desde el historial): el porcentaje inicial cuenta TODA la lista, también lo que ya está en
/// Finalizados, y un archivo a medias conserva sus bytes al devolverlo desde el historial.
/// </summary>
public sealed class RondaRevision315Progreso
{
    private static TransferItem Archivo(string nombre, long tamano, ItemState estado, long copiado = 0) => new()
    {
        Kind = ItemKind.File,
        SourcePath = @"C:\origen\" + nombre,   // Name se deriva de SourcePath (solo lectura)
        DestinationPath = @"D:\destino\" + nombre,
        RelativePath = nombre,
        Operation = OperationType.Copy,
        SizeBytes = tamano,
        State = estado,
        TransferredBytes = copiado,
    };

    [Fact]
    public void ProgresoInicial_CuentaLoYaCopiadoEnFinalizados()
    {
        var copiado = Archivo("a.bin", 100, ItemState.Completed, 100);
        var otroCopiado = Archivo("b.bin", 100, ItemState.Completed, 100);
        var pendiente = Archivo("c.bin", 200, ItemState.Pending, 50);   // 25 % a medias
        var contexto = new[] { copiado, otroCopiado, pendiente };
        var aCopiar = new[] { pendiente };

        CopyEngine.CalcularProgresoInicial(contexto, aCopiar, 1, out var total, out var hecho);

        // Lo copiado (200) + lo a medias (50) sobre el total de la lista (400): 62,5 %, no 12,5 %.
        Assert.Equal(400, total);
        Assert.Equal(250, hecho);
    }

    [Fact]
    public void ProgresoInicial_SinContarLoQueNoSeVaACopiar()
    {
        var pendiente = Archivo("c.bin", 200, ItemState.Pending);
        var fuera = Archivo("d.bin", 500, ItemState.Failed);
        var contexto = new[] { pendiente, fuera };

        CopyEngine.CalcularProgresoInicial(contexto, new[] { pendiente }, 1, out var total, out var hecho);

        Assert.Equal(200, total);
        Assert.Equal(0, hecho);
    }

    [Fact]
    public void ProgresoInicial_MultiplicaPorLosDestinosComoElResto()
    {
        var copiado = Archivo("a.bin", 100, ItemState.Completed, 100);
        var pendiente = Archivo("c.bin", 300, ItemState.Pending, 30);

        CopyEngine.CalcularProgresoInicial(new[] { copiado, pendiente }, new[] { pendiente }, 2, out var total, out var hecho);

        Assert.Equal(800, total);
        Assert.Equal(260, hecho);
    }

    [Fact]
    public void Historial_UnArchivoAMedias_ConservaSusBytesAlDevolverlo()
    {
        var aMedias = Archivo("a.bin", 1000, ItemState.Cancelled, 21);   // 2,1 %
        var registros = HistoryRestore.ToHistoryItem(aMedias);

        // Viaja por JSON, como el historial guardado en disco.
        var json = System.Text.Json.JsonSerializer.Serialize(new List<HistoryItem> { registros });
        var leidos = System.Text.Json.JsonSerializer.Deserialize<List<HistoryItem>>(json)!;

        var montados = new List<TransferItem>();
        HistoryRestore.RestoreItemsExactly(montados, leidos, _ => true);

        var devuelto = Assert.Single(montados);
        Assert.Equal(21, devuelto.TransferredBytes);
        Assert.Equal(ItemState.Cancelled, devuelto.State);
    }
}
