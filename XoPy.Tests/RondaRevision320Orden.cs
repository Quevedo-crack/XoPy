using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.2.0: «Ordenar la cola». Cada criterio (orden original, inverso, nombre, tamaño, fecha, tipo, origen, destino,
/// estado, tamaño total, llegada) se comprueba con un orden esperado concreto. Carpetas: sus hijos van detrás y juntos.
/// Usa el mismo código que la interfaz (OrdenCola.Ordenar).
/// </summary>
public sealed class RondaRevision320Orden
{
    private static TransferItem Archivo(string nombre, long tamano, string origenCarpeta = "C:\\origen", string? relativa = null)
    {
        return new TransferItem
        {
            Kind = ItemKind.File,
            SourcePath = Path.Combine(origenCarpeta, nombre),
            RelativePath = relativa ?? nombre,
            SizeBytes = tamano,
            State = ItemState.Pending,
        };
    }

    private static List<string> Nombres(IEnumerable<TransferItem> items) => items.Select(item => item.Name).ToList();

    // Llegada = orden de creación (contador global). Se crean en el orden del «original».
    private static List<TransferItem> Lista() => new()
    {
        Archivo("c.txt", 300),
        Archivo("a.zip", 100),
        Archivo("b.mp4", 200),
    };

    [Fact]
    public void OrdenOriginal_ConservaLaLlegada()
    {
        var items = Lista();
        var ordenado = OrdenCola.Ordenar(items, CampoOrden.Llegada, false, _ => DateTime.MinValue);
        Assert.Equal(new[] { "c.txt", "a.zip", "b.mp4" }, Nombres(ordenado));
    }

    [Fact]
    public void OrdenInverso_InvierteLaLlegada()
    {
        var items = Lista();
        var ordenado = OrdenCola.Ordenar(items, CampoOrden.Llegada, true, _ => DateTime.MinValue);
        Assert.Equal(new[] { "b.mp4", "a.zip", "c.txt" }, Nombres(ordenado));
    }

    [Fact]
    public void Alfabetico_Nombre()
    {
        var ordenado = OrdenCola.Ordenar(Lista(), CampoOrden.Nombre, false, _ => DateTime.MinValue);
        Assert.Equal(new[] { "a.zip", "b.mp4", "c.txt" }, Nombres(ordenado));
    }

    [Fact]
    public void Tamano_DeMenorAMayor()
    {
        var ordenado = OrdenCola.Ordenar(Lista(), CampoOrden.Tamano, false, _ => DateTime.MinValue);
        Assert.Equal(new[] { "a.zip", "b.mp4", "c.txt" }, Nombres(ordenado));
    }

    [Fact]
    public void Tamano_Invertido_MayorAMenor()
    {
        var ordenado = OrdenCola.Ordenar(Lista(), CampoOrden.Tamano, true, _ => DateTime.MinValue);
        Assert.Equal(new[] { "c.txt", "b.mp4", "a.zip" }, Nombres(ordenado));
    }

    [Fact]
    public void Fecha_UsaLaFechaDelOrigen()
    {
        var items = Lista();
        var fechas = new Dictionary<string, DateTime>
        {
            ["c.txt"] = new DateTime(2024, 3, 1), ["a.zip"] = new DateTime(2023, 1, 1), ["b.mp4"] = new DateTime(2025, 6, 1),
        };
        var ordenado = OrdenCola.Ordenar(items, CampoOrden.Modificado, false, item => fechas[item.Name]);
        Assert.Equal(new[] { "a.zip", "c.txt", "b.mp4" }, Nombres(ordenado));
    }

    [Fact]
    public void Tipo_PorExtension()
    {
        var ordenado = OrdenCola.Ordenar(Lista(), CampoOrden.Tipo, false, _ => DateTime.MinValue);
        // .mp4 < .txt < .zip
        Assert.Equal(new[] { "b.mp4", "c.txt", "a.zip" }, Nombres(ordenado));
    }

    [Fact]
    public void Origen_PorCarpetaDeOrigen()
    {
        var items = new List<TransferItem>
        {
            Archivo("uno.bin", 1, "D:\\zeta"),
            Archivo("dos.bin", 1, "D:\\alfa"),
        };
        var ordenado = OrdenCola.Ordenar(items, CampoOrden.Origen, false, _ => DateTime.MinValue);
        Assert.Equal(new[] { "dos.bin", "uno.bin" }, Nombres(ordenado));
    }

    [Fact]
    public void Destino_PorRutaRelativa()
    {
        var items = new List<TransferItem>
        {
            Archivo("x.bin", 1, relativa: "sub\\zeta.bin"),
            Archivo("y.bin", 1, relativa: "sub\\alfa.bin"),
        };
        var ordenado = OrdenCola.Ordenar(items, CampoOrden.Destino, false, _ => DateTime.MinValue);
        Assert.Equal(new[] { "y.bin", "x.bin" }, Nombres(ordenado));
    }

    [Fact]
    public void Estado_PorEstadoDelElemento()
    {
        var items = Lista();
        items[0].State = ItemState.Completed;   // c.txt
        items[1].State = ItemState.Pending;     // a.zip
        items[2].State = ItemState.Running;     // b.mp4
        var ordenado = OrdenCola.Ordenar(items, CampoOrden.Estado, false, _ => DateTime.MinValue);
        Assert.Equal(new[] { "a.zip", "b.mp4", "c.txt" }, Nombres(ordenado));
    }

    [Fact]
    public void Carpeta_SusHijosVanDetrasYJuntos_YTamanoTotalSumaHijos()
    {
        var carpeta = new TransferItem { Kind = ItemKind.Folder, Name = "carpeta", SourcePath = "C:\\o\\carpeta", SizeBytes = 0, State = ItemState.Pending };
        var hijoGrande = Archivo("grande.bin", 500, "C:\\o\\carpeta");
        hijoGrande.ParentId = carpeta.Id;
        var hijoPequeno = Archivo("pequeno.bin", 10, "C:\\o\\carpeta");
        hijoPequeno.ParentId = carpeta.Id;
        var suelto = Archivo("suelto.bin", 300);

        // Tamaño total ascendente: el suelto (300) va antes que la carpeta (510). Dentro de la carpeta, sus hijos
        // también se ordenan por tamaño (10 antes que 500) y siempre van DETRÁS de la carpeta.
        var ordenado = OrdenCola.Ordenar(new[] { carpeta, hijoGrande, hijoPequeno, suelto }, CampoOrden.TamanoTotal, false, _ => DateTime.MinValue);
        Assert.Equal(new[] { "suelto.bin", "carpeta", "pequeno.bin", "grande.bin" }, Nombres(ordenado));

        var tamanos = OrdenCola.TamanosConHijos(new[] { carpeta, hijoGrande, hijoPequeno, suelto });
        Assert.Equal(510, tamanos[carpeta.Id]);
    }

    [Fact]
    public void Carpeta_SinHijosEnLaLista_ValeSuTamanoMedido()
    {
        var carpeta = new TransferItem { Kind = ItemKind.Folder, Name = "vacia", SourcePath = "C:\\o\\vacia", SizeBytes = 42, State = ItemState.Pending };
        var tamanos = OrdenCola.TamanosConHijos(new[] { carpeta });
        Assert.Equal(42, tamanos[carpeta.Id]);
    }

    [Fact]
    public void Empates_VuelvenAlOrdenDeLlegada()
    {
        var items = new List<TransferItem> { Archivo("igual1.bin", 7), Archivo("igual2.bin", 7), Archivo("igual3.bin", 7) };
        var ordenado = OrdenCola.Ordenar(items, CampoOrden.Tamano, false, _ => DateTime.MinValue);
        Assert.Equal(new[] { "igual1.bin", "igual2.bin", "igual3.bin" }, Nombres(ordenado));
    }

    [Fact]
    public void ContenidoYCantidad_NoSePierdeNingunElemento()
    {
        var items = Lista();
        var ordenado = OrdenCola.Ordenar(items, CampoOrden.Tamano, true, _ => DateTime.MinValue);
        Assert.Equal(items.Count, ordenado.Count);
        Assert.Equal(items.Select(i => i.Id).OrderBy(id => id), ordenado.Select(i => i.Id).OrderBy(id => id));
    }
}
