using System;
using System.IO;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.4, punto 3 (ventana): la ventana de copia se REDUCE antes de mostrarse. Así no aparece un instante
/// con el tamaño de la última vez que se cerró y luego salta al mínimo. Se vigila el orden del código;
/// el aspecto real (sin parpadeo, en tamaño mínimo) se comprueba a mano en Windows.
/// </summary>
public sealed class RondaRevision314Ventana
{
    private static string Codigo(string nombre)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "XoPy"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "XoPy", nombre)).Replace("\r\n", "\n");
    }

    private static string Bloque(string codigo, string desde, string hasta)
    {
        var inicio = codigo.IndexOf(desde, StringComparison.Ordinal);
        Assert.True(inicio >= 0, "No se encuentra: " + desde);
        var fin = codigo.IndexOf(hasta, inicio, StringComparison.Ordinal);
        Assert.True(fin > inicio, "No se encuentra el final: " + hasta);
        return codigo.Substring(inicio, fin - inicio);
    }

    [Fact]
    public void AlIniciarCopia_SeReduceAntesDeMostrarla()
    {
        var bloque = Bloque(Codigo("MainForm.Queue.cs"), "var estabaALaVista = Visible", "ExpandAll(false);");
        var reducir = bloque.IndexOf("ShrinkToCopyMinimum()", StringComparison.Ordinal);
        var mostrar = bloque.IndexOf("RestoreWindow()", StringComparison.Ordinal);
        Assert.True(reducir >= 0, "Falta ShrinkToCopyMinimum en el inicio de la copia.");
        Assert.True(mostrar >= 0, "Falta RestoreWindow en el inicio de la copia.");
        Assert.True(reducir < mostrar, "La ventana se muestra antes de reducirse.");
    }

    [Fact]
    public void AlAbrirParaCopiar_SeReduceAntesDeMostrar()
    {
        var bloque = Bloque(Codigo("MainForm.Arranque.cs"), "var quiereReducida = _settings.WindowMode switch", "// El destino pedido con --to");
        var reducir = bloque.IndexOf("ShrinkToCopyMinimum()", StringComparison.Ordinal);
        var mostrar = bloque.IndexOf("RestoreWindow()", StringComparison.Ordinal);
        Assert.True(reducir >= 0 && mostrar >= 0);
        Assert.True(reducir < mostrar, "Al abrir para copiar se muestra antes de reducir.");
    }

    [Fact]
    public void AlDetenerLaCopia_LaVentanaVuelveAlTamanoMinimo()
    {
        var detener = Bloque(Codigo("MainForm.Queue.cs"), "private void StopTransfer()", "    private ");
        Assert.Contains("ShrinkToCopyMinimum()", detener);
    }
}
