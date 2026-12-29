using System.Security.Cryptography;
using System.Text.Json;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.9 (listas guardadas): esquema versionado, datos completos, compatibilidad con listas antiguas y escritura
/// atómica (contenido exacto, sin temporales sobrantes). Se comprueban contenidos, tamaños y hashes.
/// </summary>
public sealed class RondaRevision319Listas : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-listas-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision319Listas()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private static readonly JsonSerializerOptions Opciones = new() { WriteIndented = true };

    [Fact]
    public void ListaNueva_ConservaTodosLosDatos_AlIdaYVolver()
    {
        var original = new QueueSnapshot
        {
            Esquema = QueueSnapshot.EsquemaActual,
            Destination = @"D:\Destino",
            Name = "Vacaciones",
            Sources = new List<string> { @"C:\origen\a.bin", @"C:\origen\carpeta" },
            SourceDestinations = new List<string> { @"D:\Destino", @"E:\Otro" },
            ExtraDestinations = new List<string> { @"F:\copia" },
            VerifyAfterCopy = true,
            Verify = VerifyAlgorithm.Sha256,
            Conflict = ConflictPolicy.Skip,
            OnError = ErrorPolicy.Skip,
            ResumePartials = false,
            Elementos = new List<HistoryItem>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    Name = "a.bin",
                    SourcePath = @"C:\origen\a.bin",
                    RelativePath = "a.bin",
                    DestinationPath = @"D:\Destino\a.bin",
                    SizeBytes = 4096,
                    TransferredBytes = 1024,
                    State = ItemState.Paused,
                    Error = null,
                },
                new()
                {
                    Id = Guid.NewGuid(),
                    Name = "b.bin",
                    SourcePath = @"C:\origen\b.bin",
                    RelativePath = "b.bin",
                    DestinationPath = @"D:\Destino\b.bin",
                    SizeBytes = 10,
                    TransferredBytes = 0,
                    State = ItemState.Failed,
                    Error = "Acceso denegado",
                },
            },
        };

        var json = JsonSerializer.Serialize(original, Opciones);
        var leida = JsonSerializer.Deserialize<QueueSnapshot>(json)!;

        Assert.Equal(QueueSnapshot.EsquemaActual, leida.Esquema);
        Assert.Equal(ConflictPolicy.Skip, leida.Conflict);
        Assert.Equal(ErrorPolicy.Skip, leida.OnError);
        Assert.False(leida.ResumePartials);
        Assert.Equal(new[] { @"D:\Destino", @"E:\Otro" }, leida.SourceDestinations);
        Assert.Equal(2, leida.Elementos.Count);
        Assert.Equal(1024, leida.Elementos[0].TransferredBytes);
        Assert.Equal(ItemState.Paused, leida.Elementos[0].State);
        Assert.Equal("Acceso denegado", leida.Elementos[1].Error);
        Assert.Equal(ItemState.Failed, leida.Elementos[1].State);
    }

    [Fact]
    public void ListaAntigua_SinEsquema_SeLeeConValoresPorDefecto()
    {
        // Formato anterior a 3.1.9: sin «Esquema», sin políticas ni reanudación.
        const string antigua = "{\"Destination\":\"D:\\\\Destino\",\"Operation\":0,\"Sources\":[\"C:\\\\a.txt\"],\"Name\":\"Vieja\"}";

        var leida = JsonSerializer.Deserialize<QueueSnapshot>(antigua)!;

        Assert.Equal(0, leida.Esquema);
        Assert.True(leida.Esquema < QueueSnapshot.EsquemaActual);
        Assert.Equal("Vieja", leida.Name);
        Assert.Equal(new[] { @"C:\a.txt" }, leida.Sources);
        Assert.Equal(ConflictPolicy.Ask, leida.Conflict);
        Assert.True(leida.ResumePartials);
    }

    [Fact]
    public void ListaDeVersionMasNueva_SeDetecta()
    {
        var futura = JsonSerializer.Deserialize<QueueSnapshot>("{\"Esquema\":99,\"Sources\":[]}")!;
        Assert.True(futura.Esquema > QueueSnapshot.EsquemaActual);
    }

    [Fact]
    public void EscrituraAtomica_DejaElContenidoExacto_ySinTemporales()
    {
        var destino = Path.Combine(_root, "lista.xopyq");
        File.WriteAllText(destino, "contenido anterior que debe desaparecer");

        var contenido = JsonSerializer.Serialize(new QueueSnapshot { Esquema = QueueSnapshot.EsquemaActual, Name = "Nueva" }, Opciones);
        SettingsStore.WriteAtomic(destino, contenido);

        Assert.Equal(contenido, File.ReadAllText(destino));
        var bytes = File.ReadAllBytes(destino);
        Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(contenido), bytes.Length);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(contenido))),
            Convert.ToHexString(SHA256.HashData(bytes)));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }
}
