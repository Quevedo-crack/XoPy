using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 11: la ventana solo se marca como lista en la función explícita de finalización, y un fallo
/// esencial del arranque no la activa. La interfaz real (arrastre, barra, pestañas) se prueba a mano en Windows; esto
/// vigila la estructura del código que lo garantiza.
/// </summary>
public sealed class RondaRevision313Arranque
{
    private static string Codigo(string nombre)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "XoPy"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "XoPy", nombre)).Replace("\r\n", "\n");
    }

    [Fact]
    public void UiReady_SoloSeActivaEnFinalizarArranque()
    {
        var todo = string.Concat(Directory.GetFiles(Path.Combine(FindRepo(), "XoPy"), "*.cs").Select(f => File.ReadAllText(f)));
        var asignaciones = Regex.Matches(todo, @"(?m)^\s*_uiReady = true;").Count;
        Assert.Equal(1, asignaciones);

        var arranque = Codigo("MainForm.Arranque.cs");
        var inicio = arranque.IndexOf("private void FinalizarArranque(bool interfazLista)", StringComparison.Ordinal);
        Assert.True(inicio >= 0, "Falta FinalizarArranque.");
        var fin = arranque.IndexOf("\n    }\n", inicio, StringComparison.Ordinal);
        Assert.Contains("_uiReady = true;", arranque.Substring(inicio, fin - inicio));
    }

    [Fact]
    public void FalloEsencial_NoDejaLaVentanaComoLista()
    {
        var arranque = Codigo("MainForm.Arranque.cs");
        // El catch de OnShown marca el fallo, y OnShown solo finaliza con la interfaz completa.
        Assert.Contains("_arranqueFallido = true;", arranque);
        Assert.Contains("FinalizarArranque(!_arranqueFallido);", arranque);
        Assert.Contains("if (_arranqueFallido) return;", arranque);
    }

    [Fact]
    public void Esperas_TerminanConMensajeSiElArranqueFallo()
    {
        // Los pegados y arrastres que esperan la ventana no se quedan reintentando para siempre.
        var ajustes = Codigo("MainForm.Ajustes.cs");
        var queue = Codigo("MainForm.Queue.cs");
        Assert.Contains("if (_arranqueFallido)", ajustes);
        Assert.Contains("else if (_arranqueFallido)", ajustes);
        Assert.Contains("_arranqueFallido\n", queue);
    }

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "XoPy"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
