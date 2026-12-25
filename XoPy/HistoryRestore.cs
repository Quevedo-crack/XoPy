namespace XoPy;

/// <summary>
/// Guarda y devuelve los elementos de una lista de copia en el historial TAL CUAL. Lo usa «Tal como quedó»:
/// la lista vuelve con los mismos archivos, cada uno en su estado y con su destino, sin fundir carpetas que
/// tengan el mismo nombre en destinos distintos.
/// </summary>
internal static class HistoryRestore
{
    /// <summary>Foto de un elemento para el historial: lo necesario para volver a montarlo igual.</summary>
    public static HistoryItem ToHistoryItem(TransferItem item) => new()
    {
        Id = item.Id,
        Llegada = item.Llegada,
        ParentId = item.ParentId,
        Depth = item.Depth,
        Kind = item.Kind,
        Name = item.Name,
        SourcePath = item.SourcePath ?? string.Empty,
        RelativePath = item.RelativePath ?? string.Empty,
        DestinationPath = item.DestinationPath ?? string.Empty,
        DestinationRoot = item.DestinationRoot,
        Operation = item.Operation,
        RequestedOperation = item.RequestedOperation,
        SizeBytes = item.SizeBytes,
        TransferredBytes = item.TransferredBytes,
        State = item.State,
        Error = item.Error,
    };

    /// <summary>Motivo que se muestra cuando un pendiente ya no tiene origen (movido, borrado o renombrado).</summary>
    public const string OrigenNoDisponible = "No disponible: el origen ya no existe (se movió, se borró o se renombró). Añádelo de nuevo.";

    private static bool RutaExiste(string ruta) => !string.IsNullOrWhiteSpace(ruta) && (File.Exists(ruta) || Directory.Exists(ruta));

    /// <summary>
    /// Vuelve a montar los elementos guardados TAL CUAL: mismo número, mismo estado, mismo destino y misma
    /// operación. Lo que estaba a medias (medir, copiar, en pausa o verificar) vuelve como pendiente.
    /// VALIDACIÓN POR ELEMENTO (3.1.3, P2 9): cada elemento se decide por sí mismo. Lo finalizado conserva su
    /// estado aunque su origen ya no exista; un pendiente cuyo origen falta pasa a Fallido con el motivo
    /// «no disponible» (no se pone en la cola). Los identificadores son nuevos, y el vínculo padre-hijo se
    /// conserva por el identificador guardado, así que dos carpetas homónimas no se funden.
    /// </summary>
    public static void RestoreItemsExactly(List<TransferItem> items, IReadOnlyList<HistoryItem> registros, Func<string, bool>? origenExiste = null)
    {
        origenExiste ??= RutaExiste;
        var idNuevo = new Dictionary<Guid, Guid>(registros.Count);
        foreach (var registro in registros) idNuevo.TryAdd(registro.Id, Guid.NewGuid());
        foreach (var registro in registros)
        {
            var estado = registro.State is ItemState.Measuring or ItemState.Running or ItemState.Paused or ItemState.Verifying
                ? ItemState.Pending
                : registro.State;
            var error = estado == ItemState.Pending ? null : registro.Error;
            if (estado == ItemState.Pending && !origenExiste(registro.SourcePath))
            {
                estado = ItemState.Failed;
                error = OrigenNoDisponible;
            }
            var item = new TransferItem
            {
                Id = idNuevo[registro.Id],
                ParentId = registro.ParentId is { } padre && idNuevo.TryGetValue(padre, out var idPadre) ? idPadre : null,
                Depth = registro.Depth,
                Kind = registro.Kind,
                SourcePath = registro.SourcePath,
                RelativePath = registro.RelativePath,
                DestinationPath = registro.DestinationPath,
                DestinationRoot = string.IsNullOrWhiteSpace(registro.DestinationRoot) ? null : registro.DestinationRoot,
                Operation = registro.Operation,
                RequestedOperation = registro.RequestedOperation,
                SizeBytes = registro.SizeBytes,
                State = estado,
                Error = error,
                // 3.1.5: un archivo a medias conserva sus bytes; al reanudar, el progreso sigue desde ahí.
                TransferredBytes = estado is ItemState.Completed or ItemState.Skipped ? Math.Max(0, registro.SizeBytes)
                    : Math.Clamp(registro.TransferredBytes, 0, Math.Max(0, registro.SizeBytes)),
            };
            item.Name = registro.Name;
            // 3.1.4: el orden inicial se recupera tal como se guardó (0 = lista antigua: se numera al leerla).
            item.RestaurarLlegada(registro.Llegada);
            items.Add(item);
        }
    }
}
