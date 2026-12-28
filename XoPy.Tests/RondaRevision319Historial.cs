using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.9 (historial «Tal como quedó»): cada elemento se valida por sí mismo; lo ya copiado conserva su estado
/// aunque su origen ya no exista; lo que estaba a medias conserva sus bytes al reanudar; los vínculos padre-hijo
/// se recalculan con identificadores nuevos.
/// </summary>
public sealed class RondaRevision319Historial
{
    private static HistoryItem Registro(Guid id, string origen, ItemState estado, long tamano, long transferido, Guid? padre = null, ItemKind tipo = ItemKind.File) => new()
    {
        Id = id,
        ParentId = padre,
        Kind = tipo,
        Name = Path.GetFileName(origen),
        SourcePath = origen,
        RelativePath = Path.GetFileName(origen),
        DestinationPath = @"D:\destino\" + Path.GetFileName(origen),
        Operation = OperationType.Copy,
        RequestedOperation = OperationType.Copy,
        SizeBytes = tamano,
        TransferredBytes = transferido,
        State = estado,
    };

    [Fact]
    public void ElementoCopiadoConOrigenAusente_ConservaSuEstado_YPendienteSinOrigen_FallaSolo()
    {
        var idCopiado = Guid.NewGuid();
        var idPendiente = Guid.NewGuid();
        var registros = new List<HistoryItem>
        {
            Registro(idCopiado, @"C:\no\existe\hecho.bin", ItemState.Completed, 500, 500),
            Registro(idPendiente, @"C:\no\existe\falta.bin", ItemState.Pending, 800, 0),
        };
        var items = new List<TransferItem>();

        // Ningún origen existe.
        HistoryRestore.RestoreItemsExactly(items, registros, _ => false);

        Assert.Equal(2, items.Count);
        var hecho = items.Single(i => i.SourcePath.EndsWith("hecho.bin"));
        var falta = items.Single(i => i.SourcePath.EndsWith("falta.bin"));
        Assert.Equal(ItemState.Completed, hecho.State);
        Assert.Equal(500, hecho.TransferredBytes);
        Assert.Equal(ItemState.Failed, falta.State);
        Assert.Equal(HistoryRestore.OrigenNoDisponible, falta.Error);
    }

    [Fact]
    public void PausadoOEnCurso_VuelveComoPendiente_YConservaSusBytes()
    {
        var registros = new List<HistoryItem>
        {
            Registro(Guid.NewGuid(), @"C:\o\a.bin", ItemState.Paused, 1000, 400),
            Registro(Guid.NewGuid(), @"C:\o\b.bin", ItemState.Running, 1000, 250),
        };
        var items = new List<TransferItem>();

        HistoryRestore.RestoreItemsExactly(items, registros, _ => true);

        Assert.All(items, i => Assert.Equal(ItemState.Pending, i.State));
        Assert.Equal(400, items.Single(i => i.SourcePath.EndsWith("a.bin")).TransferredBytes);
        Assert.Equal(250, items.Single(i => i.SourcePath.EndsWith("b.bin")).TransferredBytes);
    }

    [Fact]
    public void VinculoPadreHijo_SeRecalculaConIdentificadoresNuevos()
    {
        var padre = Guid.NewGuid();
        var registros = new List<HistoryItem>
        {
            Registro(padre, @"C:\o\carpeta", ItemState.Pending, 0, 0, null, ItemKind.DirectoryEntry),
            Registro(Guid.NewGuid(), @"C:\o\carpeta\x.bin", ItemState.Pending, 10, 0, padre),
        };
        var items = new List<TransferItem>();

        HistoryRestore.RestoreItemsExactly(items, registros, _ => true);

        var carpeta = items.Single(i => i.Kind == ItemKind.DirectoryEntry);
        var hijo = items.Single(i => i.Kind == ItemKind.File);
        Assert.Equal(carpeta.Id, hijo.ParentId);
        Assert.NotEqual(padre, carpeta.Id);
    }
}
