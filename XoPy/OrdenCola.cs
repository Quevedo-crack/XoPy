namespace XoPy;

/// <summary>
/// Criterios de «Ordenar la cola». Es la ÚNICA lógica de orden: la interfaz la llama al ordenar y las pruebas
/// comprueban el mismo código, así que el orden que se ve y el que sigue el motor no pueden divergir.
/// </summary>
public enum CampoOrden { Nombre, Tamano, TamanoCarpeta, Tipo, Destino, Origen, Estado, TamanoTotal, Modificado, Llegada }

public static class OrdenCola
{
    /// <summary>
    /// Tamaño de cada elemento. Una carpeta vale lo que suman sus hijos (una sola pasada de abajo arriba); si no
    /// tiene hijos en la lista, vale su propio tamaño medido.
    /// </summary>
    public static Dictionary<Guid, long> TamanosConHijos(IReadOnlyList<TransferItem> items)
    {
        var sizes = new Dictionary<Guid, long>(items.Count);
        foreach (var row in items) sizes[row.Id] = Math.Max(0, row.SizeBytes);
        var propio = new Dictionary<Guid, long>(sizes);
        var sumado = new Dictionary<Guid, long>(items.Count);
        for (var i = items.Count - 1; i >= 0; i--)
        {
            var row = items[i];
            var total = sumado.TryGetValue(row.Id, out var dentro) && dentro > 0
                ? dentro
                : propio.TryGetValue(row.Id, out var mio) ? mio : 0;
            sizes[row.Id] = total;
            if (row.ParentId is not { } padre) continue;
            sumado[padre] = (sumado.TryGetValue(padre, out var previo) ? previo : 0) + total;
        }
        return sizes;
    }

    public static string ClaveTipo(TransferItem item)
    {
        var extension = Path.GetExtension(item.Name);
        return string.IsNullOrEmpty(extension) ? "\uFFFF" + item.Name : extension + "\u0000" + item.Name;
    }

    public static string ClaveOrigen(TransferItem item)
    {
        var directory = Path.GetDirectoryName(item.SourcePath);
        return string.IsNullOrEmpty(directory) ? item.Name : directory;
    }

    public static string ClaveDestino(TransferItem item) =>
        string.IsNullOrWhiteSpace(item.RelativePath) ? item.Name : item.RelativePath;

    /// <summary>Comparador por criterio. Los empates se resuelven fuera (llegada y después Id).</summary>
    public static Comparison<TransferItem> Comparador(CampoOrden campo, IReadOnlyDictionary<Guid, long> tamanos, Func<TransferItem, DateTime> modificado) => campo switch
    {
        CampoOrden.Tamano => (left, right) => tamanos[left.Id].CompareTo(tamanos[right.Id]),
        CampoOrden.TamanoCarpeta => (left, right) => tamanos[left.Id].CompareTo(tamanos[right.Id]),
        CampoOrden.TamanoTotal => (left, right) => tamanos[left.Id].CompareTo(tamanos[right.Id]),
        CampoOrden.Tipo => (left, right) => string.Compare(ClaveTipo(left), ClaveTipo(right), StringComparison.OrdinalIgnoreCase),
        CampoOrden.Destino => (left, right) => string.Compare(ClaveDestino(left), ClaveDestino(right), StringComparison.OrdinalIgnoreCase),
        CampoOrden.Origen => (left, right) => string.Compare(ClaveOrigen(left), ClaveOrigen(right), StringComparison.OrdinalIgnoreCase),
        CampoOrden.Estado => (left, right) => left.State.CompareTo(right.State),
        CampoOrden.Modificado => (left, right) => modificado(left).CompareTo(modificado(right)),
        CampoOrden.Llegada => (left, right) => left.Llegada.CompareTo(right.Llegada),
        _ => (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name),
    };

    /// <summary>
    /// Devuelve la lista en el orden pedido. Los hijos de una carpeta siempre van DETRÁS de ella y juntos
    /// (recorrido en profundidad); cada nivel se ordena con el mismo criterio.
    /// </summary>
    public static List<TransferItem> Ordenar(IReadOnlyList<TransferItem> items, CampoOrden campo, bool invertir, Func<TransferItem, DateTime> modificado)
    {
        var tamanos = TamanosConHijos(items);
        var comparador = Comparador(campo, tamanos, modificado);
        int Orden(TransferItem left, TransferItem right)
        {
            var porCriterio = invertir ? comparador(right, left) : comparador(left, right);
            if (porCriterio != 0) return porCriterio;
            // Orden estable: los empates vuelven al orden de llegada; desempate final por Id (determinista).
            var porLlegada = left.Llegada.CompareTo(right.Llegada);
            return porLlegada != 0 ? porLlegada : left.Id.CompareTo(right.Id);
        }

        var raices = items.Where(item => item.ParentId is null).ToList();
        raices.Sort(Orden);

        var hijos = new Dictionary<Guid, List<TransferItem>>();
        foreach (var item in items.Where(item => item.ParentId is not null))
        {
            if (!hijos.TryGetValue(item.ParentId!.Value, out var lista))
                hijos[item.ParentId.Value] = lista = new List<TransferItem>();
            lista.Add(item);
        }
        foreach (var lista in hijos.Values) lista.Sort(Orden);

        var rebuilt = new List<TransferItem>(items.Count);
        var pending = new Stack<TransferItem>();
        for (var index = raices.Count - 1; index >= 0; index--) pending.Push(raices[index]);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            rebuilt.Add(node);
            if (!hijos.TryGetValue(node.Id, out var kids)) continue;
            for (var index = kids.Count - 1; index >= 0; index--) pending.Push(kids[index]);
        }
        return rebuilt;
    }
}
