using System;
using System.IO;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.4 (arrastre desde el Explorador hacia XoPy elevado).
/// 1) Los filtros UIPI de la ventana principal se aplican al crearse su identificador (OnHandleCreated), no en
///    BuildUi: en el registro del usuario BuildUi corre DESPUÉS de «MF-OnHandleCreated» y un HandleCreated enganchado
///    allí nunca se dispara para el formulario.
/// 2) El diagnóstico de arrastre se vuelca al momento (FileLog.Ahora) y el movimiento del ratón no escribe en el registro.
/// Se vigila el orden y la forma del código; el arrastre real requiere prueba física en Windows.
/// </summary>
public sealed class RondaRevision314Uipi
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
    public void FiltrosUipi_SeAplicanAlCrearseElIdentificadorDelFormulario()
    {
        var formulario = Codigo("MainForm.cs");
        var alCrear = Metodo(formulario, "protected override void OnHandleCreated(EventArgs e)");
        var retornoTemaClaro = alCrear.IndexOf("if (!_settings.DarkTheme) return;", StringComparison.Ordinal);
        var filtro = alCrear.IndexOf("PermitDropsFromLowerIntegrity(Handle);", StringComparison.Ordinal);
        Assert.True(filtro >= 0, "OnHandleCreated no aplica el filtro UIPI.");
        Assert.True(retornoTemaClaro < 0 || filtro < retornoTemaClaro, "El filtro queda detrás del retorno por tema claro.");

        var construccion = Metodo(formulario, "private void BuildUi()");
        Assert.DoesNotContain("HandleCreated += (_, _) => { PermitDropsFromLowerIntegrity(Handle)", construccion);
    }

    [Fact]
    public void Diagnostico_SeVuelcaAlMomentoYElMovimientoNoEscribe()
    {
        var motor = Codigo("CopyEngine.cs");
        var ahora = Metodo(motor, "public static void Ahora(string message)");
        Assert.Contains("_writer.Flush();", ahora);

        var queue = Codigo("MainForm.Queue.cs");
        // FileDragOver tiene cuerpo de expresión: se toma solo hasta la línea en blanco siguiente.
        var inicioOver = queue.IndexOf("private void FileDragOver(object? sender, DragEventArgs e)", StringComparison.Ordinal);
        Assert.True(inicioOver >= 0, "No se encuentra FileDragOver.");
        var over = queue.Substring(inicioOver, queue.IndexOf("\n\n", inicioOver, StringComparison.Ordinal) - inicioOver);
        Assert.DoesNotContain("Ahora(", over);
        var listaOver = Metodo(queue, "private void ListDragOver(object? sender, DragEventArgs e)");
        Assert.DoesNotContain("Ahora(", listaOver);
        var entrada = Metodo(queue, "private void FileDragEnter(object? sender, DragEventArgs e)");
        Assert.Contains("FileLog.Ahora(", entrada);
    }
}
