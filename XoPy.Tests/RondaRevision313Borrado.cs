using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 1: el borrado seguro nunca debe recorrer ni sobrescribir el destino de un enlace raíz.
/// Son pruebas de WINDOWS (junctions, enlaces simbólicos, ACL reales). Se ejecutan en el CI de Windows.
/// </summary>
public sealed class RondaRevision313Borrado : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-r313-borrado-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision313Borrado() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        // Un enlace se elimina como ENLACE (sin recorrer su destino) antes del borrado recursivo. Solo se miran
        // los hijos directos de la raíz de la prueba: nunca se desciende por dentro de una unión.
        foreach (var hijo in Directory.EnumerateFileSystemEntries(_root).ToList())
        {
            if (!CopyEngine.EsPuntoDeReanalisis(hijo)) continue;
            try
            {
                if (Directory.Exists(hijo)) Directory.Delete(hijo, false);
                else File.Delete(hijo);
            }
            catch { }
        }
        try { Directory.Delete(_root, true); } catch { }
    }

    private static bool Mklink(string argumentos)
    {
        var info = new ProcessStartInfo("cmd.exe", "/c mklink " + argumentos)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var proceso = Process.Start(info)!;
        proceso.StandardOutput.ReadToEnd();
        proceso.StandardError.ReadToEnd();
        proceso.WaitForExit(20000);
        return proceso.ExitCode == 0;
    }

    private static (TransferItem item, EngineOptions options) Borrado(string ruta, int pasadas)
    {
        var item = new TransferItem
        {
            Kind = Directory.Exists(ruta) ? ItemKind.Folder : ItemKind.File,
            Operation = OperationType.Delete,
            SourcePath = ruta,
            RelativePath = Path.GetFileName(ruta),
            SizeBytes = 0,
            State = ItemState.Pending,
        };
        var options = new EngineOptions
        {
            Destination = Path.GetTempPath(),
            Conflict = ConflictPolicy.Overwrite,
            OnError = ErrorPolicy.Skip,
            Parallelism = 1,
            PreserveTimestamps = false,
            Engine = CopyEngineKind.Managed,
            UseRecycleBin = false,
            SecureDeletePasses = pasadas,
        };
        return (item, options);
    }

    private static void Ejecutar(TransferItem item, EngineOptions options)
    {
        var engine = new CopyEngine();
        Assert.True(engine.Start(new[] { item }, options));
        var limite = DateTime.UtcNow.AddSeconds(60);
        while (engine.IsRunning && DateTime.UtcNow < limite) Thread.Sleep(20);
    }

    private static Dictionary<string, string> Sentinelas(string carpeta)
    {
        Directory.CreateDirectory(Path.Combine(carpeta, "sub"));
        var datos = new Dictionary<string, string>();
        for (var i = 0; i < 3; i++)
        {
            var ruta = Path.Combine(carpeta, $"centinela-{i}.txt");
            datos[ruta] = $"CONTENIDO EXTERNO {i} — no debe cambiar";
            File.WriteAllText(ruta, datos[ruta]);
        }
        var anidado = Path.Combine(carpeta, "sub", "anidado.txt");
        datos[anidado] = "ANIDADO EXTERNO — no debe cambiar";
        File.WriteAllText(anidado, datos[anidado]);
        return datos;
    }

    private static void AssertSinCambios(Dictionary<string, string> datos)
    {
        foreach (var (ruta, esperado) in datos)
        {
            Assert.True(File.Exists(ruta), "Se ha borrado un archivo del destino: " + ruta);
            Assert.Equal(esperado, File.ReadAllText(ruta));
        }
    }

    [Fact]
    public void Junction_RaizBorradoNormal_NoRecorreNiBorraElDestino()
    {
        var externo = Path.Combine(_root, "externo");
        var datos = Sentinelas(externo);
        var enlace = Path.Combine(_root, "enlace");
        Assert.True(Mklink("/J \"" + enlace + "\" \"" + externo + "\""), "No se pudo crear la junction de prueba.");

        var recorridos = CopyEngine.EnumerateFiles(enlace).ToList();
        Assert.Empty(recorridos);

        var (item, options) = Borrado(enlace, 0);
        Ejecutar(item, options);

        Assert.Equal(ItemState.Failed, item.State);
        Assert.Contains("Omitido por seguridad", item.Error ?? string.Empty);
        AssertSinCambios(datos);
        Assert.True(CopyEngine.EsPuntoDeReanalisis(enlace), "La junction no debería haberse eliminado.");
    }

    [Fact]
    public void Junction_RaizBorradoSeguro_NoSobrescribeNiBorraElDestino()
    {
        var externo = Path.Combine(_root, "externo2");
        var datos = Sentinelas(externo);
        var enlace = Path.Combine(_root, "enlace2");
        Assert.True(Mklink("/J \"" + enlace + "\" \"" + externo + "\""), "No se pudo crear la junction de prueba.");

        var (item, options) = Borrado(enlace, 2);
        Ejecutar(item, options);

        Assert.Equal(ItemState.Failed, item.State);
        AssertSinCambios(datos);
    }

    [Fact]
    public void EnlaceDeArchivo_BorradoSeguro_NoSobrescribeElDestino()
    {
        var destino = Path.Combine(_root, "destino.txt");
        const string contenido = "DESTINO REAL — no debe sobrescribirse";
        File.WriteAllText(destino, contenido);
        var enlace = Path.Combine(_root, "enlace.txt");
        Assert.True(Mklink("\"" + enlace + "\" \"" + destino + "\""), "No se pudo crear el enlace simbólico de prueba.");

        var (item, options) = Borrado(enlace, 1);
        Ejecutar(item, options);

        Assert.Equal(ItemState.Failed, item.State);
        Assert.Equal(contenido, File.ReadAllText(destino));
    }
}
