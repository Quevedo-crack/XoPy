using System;
using System.IO;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.4 (arrastre desde el Explorador): un proceso SIN elevar que entrega archivos no puede retener el mutex
/// de instancia única mientras espera a la instancia elevada. Si lo retiene, la instancia elevada que arranca
/// después se considera «no primera» y tarda en abrir su ventana. Verificado en el registro del usuario
/// (startup-2.log, 23:09:29 y 23:09:37). Se vigila el orden del código; el arrastre real requiere prueba en Windows.
/// </summary>
public sealed class RondaRevision314Tuberia
{
    private static string Codigo(string nombre)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "XoPy"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "XoPy", nombre)).Replace("\r\n", "\n");
    }

    [Fact]
    public void SinElevar_SueltaElMutexAntesDeEsperarALaInstanciaElevada()
    {
        var programa = Codigo("Program.cs");
        var inicio = programa.IndexOf("Proceso sin elevar: entregar a la instancia en segundo plano", StringComparison.Ordinal);
        Assert.True(inicio >= 0, "No se encuentra la rama de proceso sin elevar.");
        var espera = programa.IndexOf("DeliverOrStartServer(request);", inicio, StringComparison.Ordinal);
        Assert.True(espera > inicio, "No se encuentra la espera a la instancia elevada.");
        var tramo = programa.Substring(inicio, espera - inicio);
        Assert.Contains("mutex?.Dispose();", tramo);
        Assert.Contains("mutex = null;", tramo);
    }
}
