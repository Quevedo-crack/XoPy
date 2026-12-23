using System.Text.Json;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Punto 5: las correcciones del historial («Tal como quedó», «Sin copiar») también en listas guardadas.</summary>
public class RondaRevision312Listas
{
    [Fact]
    public void ListaGuardada_ConservaSinCopiarYDestinoPropioAlAbrirla()
    {
        var carpeta = new TransferItem { Id = Guid.NewGuid(), Kind = ItemKind.Folder, Operation = OperationType.Copy, SourcePath = @"C:\origen\carpeta", Name = "carpeta", State = ItemState.Completed };
        var hijo = new TransferItem { Id = Guid.NewGuid(), ParentId = carpeta.Id, Depth = 1, Kind = ItemKind.File, Operation = OperationType.Copy, SourcePath = @"C:\origen\carpeta\h.bin", RelativePath = @"carpeta\h.bin", SizeBytes = 10, State = ItemState.Skipped, Error = "Omitido" };
        var propio = new TransferItem { Id = Guid.NewGuid(), Kind = ItemKind.File, Operation = OperationType.Copy, SourcePath = @"C:\origen\p.bin", RelativePath = "p.bin", SizeBytes = 5, State = ItemState.Failed, Error = "Error", DestinationRoot = @"D:\propio" };
        var pendiente = new TransferItem { Id = Guid.NewGuid(), Kind = ItemKind.File, Operation = OperationType.Copy, SourcePath = @"C:\origen\q.bin", RelativePath = "q.bin", SizeBytes = 7, State = ItemState.Pending };

        var snapshot = new QueueSnapshot
        {
            Destination = @"E:\destino",
            Elementos = new[] { carpeta, hijo, propio, pendiente }.Select(HistoryRestore.ToHistoryItem).ToList(),
        };
        var json = JsonSerializer.Serialize(snapshot);
        var leido = JsonSerializer.Deserialize<QueueSnapshot>(json);

        var montados = new List<TransferItem>();
        // Prueba de fidelidad del estado: los orígenes de ejemplo no existen, se dan por existentes (ver RondaRevision313Historial).
        HistoryRestore.RestoreItemsExactly(montados, leido!.Elementos, _ => true);

        Assert.Equal(4, montados.Count);
        var carpetaM = montados.Single(i => i.Kind == ItemKind.Folder);
        var hijoM = montados.Single(i => i.SourcePath.EndsWith("h.bin", StringComparison.Ordinal));
        var propioM = montados.Single(i => i.SourcePath.EndsWith("p.bin", StringComparison.Ordinal));
        var pendienteM = montados.Single(i => i.SourcePath.EndsWith("q.bin", StringComparison.Ordinal));
        Assert.Equal(ItemState.Skipped, hijoM.State);             // lo saltado sigue saltado
        Assert.Equal(carpetaM.Id, hijoM.ParentId);                 // la carpeta conserva a sus hijos
        Assert.Equal(ItemState.Failed, propioM.State);            // «Sin copiar» con error no desaparece
        Assert.Equal(@"D:\propio", propioM.DestinationRoot);      // y conserva su destino propio
        Assert.Equal(ItemState.Pending, pendienteM.State);
    }

    [Fact]
    public void ListaAntigua_SinElementos_SigueAbriendoseComoAntes()
    {
        // Listas guardadas antes de 3.1.2 no traen «Elementos»: deben leerse sin error y sin estado exacto.
        var antigua = "{\"Destination\":\"E:\\\\d\",\"Sources\":[\"C:\\\\a.bin\"],\"SourceDestinations\":[\"\"]}";
        var snapshot = JsonSerializer.Deserialize<QueueSnapshot>(antigua);
        Assert.NotNull(snapshot);
        Assert.Empty(snapshot!.Elementos);
        Assert.Single(snapshot.Sources);
    }
}
