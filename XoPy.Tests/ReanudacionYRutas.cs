using System.Diagnostics;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// Dos fallos revisados en 3.0.3: (1) una copia reanudada cuyo original cambió por dentro conservando
/// tamaño y fecha se mezclaba; (2) la carpeta protegida se esquivaba con uniones y prefijos \\?\.
/// </summary>
public sealed class ReanudacionYRutas : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-rr-" + Guid.NewGuid().ToString("N")[..8]);

    public ReanudacionYRutas() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private static EngineOptions OpcionesGestionadas(string destino) => new()
    {
        Destination = destino,
        Conflict = ConflictPolicy.Overwrite,
        OnError = ErrorPolicy.Skip,
        Parallelism = 1,
        PreserveTimestamps = false,
        Engine = CopyEngineKind.Managed,
        UseRecycleBin = false,
        Verify = VerifyAlgorithm.None,
        VerifyAfterCopy = false,
        ResumePartials = true,
    };

    private static void Copiar(string archivo, string destino, long tamano, out TransferItem item)
    {
        item = new TransferItem
        {
            Kind = ItemKind.File,
            Operation = OperationType.Copy,
            SourcePath = archivo,
            RelativePath = Path.GetFileName(archivo),
            SizeBytes = tamano,
            State = ItemState.Pending,
        };
        var engine = new CopyEngine();
        Assert.True(engine.Start(new[] { item }, OpcionesGestionadas(destino)));
        var limite = DateTime.UtcNow.AddSeconds(60);
        while (engine.IsRunning && DateTime.UtcNow < limite) Thread.Sleep(20);
    }

    [Fact]
    public void ReanudadaConOrigenQueCambioPorDentro_SeCopiaEntera()
    {
        var origen = Path.Combine(_root, "origen");
        Directory.CreateDirectory(origen);
        var archivo = Path.Combine(origen, "a.bin");
        var nuevo = new byte[64 * 1024];
        new Random(7).NextBytes(nuevo);
        File.WriteAllBytes(archivo, nuevo);
        var fecha = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(archivo, fecha);

        // El trozo es de OTRO contenido, con el mismo tamaño y la misma fecha que el original actual.
        var destino = Path.Combine(_root, "destino");
        Directory.CreateDirectory(destino);
        var temp = Path.Combine(destino, CopyEngine.TempName("a.bin", "xopy-part"));
        var viejo = new byte[16 * 1024];
        new Random(9).NextBytes(viejo);
        File.WriteAllBytes(temp, viejo);
        File.WriteAllText(temp + ".id", $"{nuevo.Length}|{fecha.Ticks}");

        Copiar(archivo, destino, nuevo.Length, out var item);

        var copia = File.ReadAllBytes(Path.Combine(destino, "a.bin"));
        Assert.True(copia.AsSpan().SequenceEqual(nuevo),
            $"la copia reanudada mezcla dos contenidos (estado={item.State}, error=\"{item.Error}\")");
    }

    [Fact]
    public void ReanudadaConMismoOrigen_TerminaBien()
    {
        var origen = Path.Combine(_root, "origen");
        Directory.CreateDirectory(origen);
        var archivo = Path.Combine(origen, "b.bin");
        var datos = new byte[64 * 1024];
        new Random(11).NextBytes(datos);
        File.WriteAllBytes(archivo, datos);
        var fecha = new DateTime(2021, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(archivo, fecha);

        // Trozo CORRECTO: el principio del mismo contenido.
        var destino = Path.Combine(_root, "destino");
        Directory.CreateDirectory(destino);
        var temp = Path.Combine(destino, CopyEngine.TempName("b.bin", "xopy-part"));
        File.WriteAllBytes(temp, datos[..(16 * 1024)]);
        File.WriteAllText(temp + ".id", $"{datos.Length}|{fecha.Ticks}");

        Copiar(archivo, destino, datos.Length, out _);

        Assert.True(File.ReadAllBytes(Path.Combine(destino, "b.bin")).AsSpan().SequenceEqual(datos));
    }

    [Fact]
    public void PrefijoDeDispositivo_NoEsquivaLaCarpetaProtegida()
    {
        var pf = Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files";
        Assert.True(RutasProtegidas.EsProtegida(@"\\?\" + Path.Combine(pf, "XoPyPrueba")));
        Assert.True(RutasProtegidas.EsProtegida(@"\\.\" + Path.Combine(pf, "XoPyPrueba")));
    }

    [Fact]
    public void AdministrativoLocal_NoEsquivaLaCarpetaProtegida()
    {
        var pf = Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files";
        var unc = @"\\localhost\" + pf[0] + "$" + pf.Substring(2) + @"\XoPyPrueba";
        Assert.True(RutasProtegidas.EsProtegida(unc));
    }

    [Fact]
    public void Union_HaciaCarpetaProtegida_SeDetecta()
    {
        var pf = Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files";
        var union = Path.Combine(_root, "union");
        var proceso = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{union}\" \"{pf}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        proceso?.WaitForExit(15000);
        // Sin permiso para crear uniones en este entorno no hay nada que comprobar.
        if (proceso is null || proceso.ExitCode != 0 || !Directory.Exists(union)) return;
        Assert.True(RutasProtegidas.EsProtegida(Path.Combine(union, "Prueba archivo.txt")));
    }

    [Fact]
    public void CarpetaDelUsuario_NoEsProtegida()
    {
        var propia = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "XoPyPrueba", "x.txt");
        Assert.False(RutasProtegidas.EsProtegida(propia));
    }
}
