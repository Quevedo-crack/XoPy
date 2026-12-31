using System;
using System.IO;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.4, puntos 4a y 4b de 3.1.3, que estaban verificados solo leyendo el código. Estas pruebas fijan las dos
/// garantías para que una regresión rompa CI:
///   4a: un fallo fatal SIEMPRE llega al usuario (ventana de XoPy y, si falla, el cuadro nativo de Windows).
///   4b: con el límite de velocidad activo, una cancelación no deja una lectura en vuelo sobre un búfer ya devuelto.
/// La prueba de comportamiento real (límite activo + Cancelar) sigue siendo manual en Windows.
/// </summary>
public sealed class RondaRevision314Fallos
{
    private static string Codigo(string nombre)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "XoPy"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "XoPy", nombre)).Replace("\r\n", "\n");
    }

    private static string Metodo(string codigo, string firma)
    {
        var inicio = codigo.IndexOf(firma, StringComparison.Ordinal);
        Assert.True(inicio >= 0, "No se encuentra: " + firma);
        var fin = codigo.IndexOf("\n    }\n", inicio, StringComparison.Ordinal);
        Assert.True(fin > inicio, "No se encuentra el final de: " + firma);
        return codigo.Substring(inicio, fin - inicio);
    }

    [Fact]
    public void AvisoFatal_TienePlanDeRespaldoYSeRegistra()
    {
        var cuerpo = Metodo(Codigo("Program.cs"), "internal static void AvisoSeguro(string texto, MessageBoxIcon icono)");
        Assert.Contains("XoMessage.Show(texto", cuerpo);
        Assert.Contains("MessageBox.Show(", cuerpo);
        Assert.Contains("Log(", cuerpo);
        Assert.DoesNotContain("catch { }", cuerpo);
    }

    [Fact]
    public void Cancelacion_ConLimiteActivo_EsperaLaLecturaEnVuelo()
    {
        var motor = Codigo("CopyEngine.cs");
        // 3.2.1: el freno va ANTES de lanzar la lectura en vuelo. Si el límite lanza, aún no hay lectura pendiente;
        // y la espera final sigue cubriendo cualquier lectura que sí esté en vuelo.
        var freno = motor.IndexOf("await ThrottleAsync(read, throttle, options, token)", StringComparison.Ordinal);
        var lecturaEnVuelo = motor.IndexOf("lecturaEnVuelo = reading;", StringComparison.Ordinal);
        Assert.True(freno > 0 && lecturaEnVuelo > freno, "El freno de velocidad debe ir antes de lanzar la lectura en vuelo.");
        var fin = motor.IndexOf("ReturnBuffer(bufferA);", StringComparison.Ordinal);
        var esperaFinal = motor.IndexOf("await lecturaEnVuelo.ConfigureAwait(false)", StringComparison.Ordinal);
        Assert.True(esperaFinal > 0 && esperaFinal < fin, "El finally no espera la lectura en vuelo antes de devolver los búferes.");
    }
}
