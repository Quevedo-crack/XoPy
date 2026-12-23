using System;
using System.IO;
using System.Linq;
using Xunit;

namespace XoPy.Tests;

/// <summary>P1 (3) y (5): comprobaciones del guion del instalador (Inno Setup) y de la versión.</summary>
public class RondaRevision312Instalador
{
    private static string LeerInstalador()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "installer", "XoPy.iss")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        // En Windows, git puede dejar CRLF (autocrlf): se normaliza para que las comprobaciones sean iguales.
        return File.ReadAllText(Path.Combine(dir!.FullName, "installer", "XoPy.iss")).Replace("\r\n", "\n");
    }

    [Fact]
    public void Instalador_AppMutexConUnaSolaBarra()
    {
        // Inno Setup no interpreta «\» como escape: «Local\\» daba un nombre de mutex distinto del de la app.
        var lineas = LeerInstalador().Split('\n').Where(l => l.StartsWith("AppMutex=", StringComparison.Ordinal)).ToList();
        Assert.Single(lineas);
        Assert.Equal(@"AppMutex=Local\XoPy.SingleInstance.5C1A93", lineas[0].TrimEnd('\r'));
    }

    [Fact]
    public void Instalador_TareaElevadaNoSeCreaEnCarpetaEscribiblePorUsuarios()
    {
        var texto = LeerInstalador();
        // Solo las órdenes reales (Filename:), no los comentarios que las mencionan.
        var lineasHighest = texto.Split('\n')
            .Where(l => l.StartsWith("Filename:", StringComparison.Ordinal) && l.Contains("/RL HIGHEST", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(2, lineasHighest.Count);
        foreach (var linea in lineasHighest)
            Assert.Contains("ElevatedTaskForbidden", linea);
        Assert.Contains("function AppDirWritableByUsers", texto);
        Assert.Contains("icacls", texto);
    }

    [Fact]
    public void Versiones_Coinciden_Con_El_Proyecto()
    {
        // 3.1.3: la versión esperada se lee del csproj (ya no se fija un número a mano en cada ronda).
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "XoPy", "XoPy.csproj"))) raiz = raiz.Parent;
        Assert.NotNull(raiz);
        var csproj = File.ReadAllText(Path.Combine(raiz!.FullName, "XoPy", "XoPy.csproj"));
        var version = System.Text.RegularExpressions.Regex.Match(csproj, @"<Version>([0-9.]+)</Version>").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(version), "El csproj debe declarar Version.");

        var texto = LeerInstalador();
        Assert.Contains("AppVersion=" + version + "\n", texto);
        Assert.Contains("VersionInfoVersion=" + version + ".0", texto);
    }
}
