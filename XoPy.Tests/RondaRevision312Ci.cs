using System.Linq;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace XoPy.Tests;

/// <summary>P1 (6): reglas de la CI (permisos de solo lectura, acciones por SHA, Inno Setup con versión fija).</summary>
public class RondaRevision312Ci
{
    private static string RaizDelRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".github", "workflows")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Theory]
    [InlineData("build-windows-x64.yml")]
    [InlineData("ui-preview.yml")]
    public void Ci_PermisosDeSoloLecturaPorDefecto(string flujo)
    {
        var texto = File.ReadAllText(Path.Combine(RaizDelRepo(), ".github", "workflows", flujo));
        Assert.Matches(new Regex(@"(?m)^permissions:\s*\r?\n\s+contents: read"), texto);
    }

    [Theory]
    [InlineData("build-windows-x64.yml")]
    [InlineData("ui-preview.yml")]
    public void Ci_AccionesDeTercerosFijadasPorSha(string flujo)
    {
        var texto = File.ReadAllText(Path.Combine(RaizDelRepo(), ".github", "workflows", flujo));
        foreach (Match uso in Regex.Matches(texto, @"(?m)uses:\s*(\S+)"))
        {
            // Todas las acciones (incluidas las de GitHub) van fijadas a un SHA completo de 40 caracteres.
            Assert.Matches(new Regex(@"@[0-9a-f]{40}$"), uso.Groups[1].Value);
        }
    }

    [Fact]
    public void Ci_InnoSetupConVersionFija()
    {
        var texto = File.ReadAllText(Path.Combine(RaizDelRepo(), ".github", "workflows", "build-windows-x64.yml"));
        Assert.Contains("choco install innosetup --version 6.7.1", texto);
        Assert.DoesNotContain("choco install innosetup --yes", texto);
    }

    [Fact]
    public void Ci_DependabotConfigurado()
    {
        var texto = File.ReadAllText(Path.Combine(RaizDelRepo(), ".github", "dependabot.yml"));
        Assert.Contains("package-ecosystem: \"github-actions\"", texto);
    }
}

/// <summary>P1 (5): el AppMutex del instalador debe ser EXACTAMENTE el mutex de la aplicación.</summary>
public class RondaRevision312InstaladorMutex
{
    [Fact]
    public void Instalador_AppMutexIgualQueElMutexDeLaAplicacion()
    {
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !Directory.Exists(Path.Combine(raiz.FullName, "installer"))) raiz = raiz.Parent;
        Assert.NotNull(raiz);
        var iss = File.ReadAllText(Path.Combine(raiz!.FullName, "installer", "XoPy.iss"));
        var linea = iss.Split('\n').Select(l => l.Trim()).Single(l => l.StartsWith("AppMutex=", StringComparison.Ordinal));
        // En Inno Setup la barra no es de escape: el valor debe coincidir byte a byte con el de C#.
        Assert.Equal(XoPy.Ipc.MutexName, linea.Substring("AppMutex=".Length));
    }
}
