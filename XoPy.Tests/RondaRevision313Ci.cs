using System;
using System.IO;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 18: el código del PR se compila y ejecuta en jobs SIN permiso de escritura. La escritura
/// (releases y commit de capturas) queda en un job aparte, y una release existente no se sobrescribe.
/// </summary>
public sealed class RondaRevision313Ci
{
    /// <summary>Lee un flujo con finales de línea NORMALIZADOS: en Windows el checkout puede dejar CRLF (autocrlf).</summary>
    private static string Flujo(string nombre)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".github", "workflows"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, ".github", "workflows", nombre)).Replace("\r\n", "\n");
    }

    /// <summary>
    /// Texto de un job: desde la línea «  nombre:» hasta la siguiente cabecera de job (dos espacios, sin «#»).
    /// Trabaja por líneas para no depender de finales de línea ni de expresiones multilínea.
    /// </summary>
    private static string Job(string texto, string nombre)
    {
        var lineas = texto.Split('\n');
        var inicio = Array.FindIndex(lineas, l => l.TrimEnd() == "  " + nombre + ":");
        Assert.True(inicio >= 0, $"No existe el job {nombre}.");
        var fin = Array.FindIndex(lineas, inicio + 1, l =>
            l.Length > 3 && l[0] == ' ' && l[1] == ' ' && l[2] != ' ' && l[2] != '#' && l.TrimEnd().EndsWith(':'));
        if (fin < 0) fin = lineas.Length;
        return string.Join("\n", lineas, inicio, fin - inicio);
    }

    [Fact]
    public void Build_JobDeCompilacionSinEscritura()
    {
        var build = Job(Flujo("build-windows-x64.yml"), "build");
        Assert.Contains("contents: read", build);
        Assert.DoesNotContain("contents: write", build);
    }

    [Fact]
    public void Build_SoloElJobPublicarTieneEscritura()
    {
        var texto = Flujo("build-windows-x64.yml");
        var publicar = Job(texto, "publicar");
        Assert.Contains("contents: write", publicar);
        Assert.Equal(1, CuentaEscritura(texto));
        Assert.Contains("needs: build", publicar);
    }

    [Fact]
    public void Build_UnaReleaseExistenteNoSeSobrescribe()
    {
        var texto = Flujo("build-windows-x64.yml");
        Assert.DoesNotContain("--clobber", texto);
        Assert.Contains("no se sobrescribe", texto);
    }

    [Fact]
    public void UiPreview_JobDeCapturasSinEscritura()
    {
        var captura = Job(Flujo("ui-preview.yml"), "screenshot");
        Assert.Contains("contents: read", captura);
        Assert.DoesNotContain("contents: write", captura);
        Assert.DoesNotContain("git push", captura);
    }

    [Fact]
    public void UiPreview_SoloPublicarCapturasTieneEscritura()
    {
        var texto = Flujo("ui-preview.yml");
        var publicar = Job(texto, "publicar-capturas");
        Assert.Contains("contents: write", publicar);
        Assert.Equal(1, CuentaEscritura(texto));
        Assert.Contains("git push origin", publicar);
    }

    private static int CuentaEscritura(string texto)
    {
        var n = 0; var i = 0;
        while ((i = texto.IndexOf("contents: write", i, StringComparison.Ordinal)) >= 0) { n++; i += 1; }
        return n;
    }
}
