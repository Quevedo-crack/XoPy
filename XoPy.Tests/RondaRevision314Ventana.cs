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
    public void AlIniciarCopia_SeReduceAntesDeTocarLaVentana()
    {
        // 3.2.5: la reducción va ANTES de refrescar filas y barra, de arrancar el motor y de mostrar la ventana.
        // Si se hace después, la ventana se pinta un instante maximizada (lo que reportó el usuario).
        var bloque = Bloque(Codigo("MainForm.Queue.cs"), "EndRunOverrides();", "ExpandAll(false);");
        var reducir = bloque.IndexOf("ShrinkToCopyMinimum()", StringComparison.Ordinal);
        var refrescar = bloque.IndexOf("SyncRows();", StringComparison.Ordinal);
        var arrancar = bloque.IndexOf("engine.Start(targets, options)", StringComparison.Ordinal);
        var mostrar = bloque.IndexOf("RestoreWindow()", StringComparison.Ordinal);
        Assert.True(reducir >= 0, "Falta ShrinkToCopyMinimum en el inicio de la copia.");
        Assert.True(refrescar >= 0 && arrancar >= 0 && mostrar >= 0, "Falta un paso del inicio de la copia.");
        Assert.True(reducir < refrescar, "La interfaz se refresca con la ventana todavía grande.");
        Assert.True(reducir < arrancar, "El motor arranca antes de reducir la ventana.");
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
    public void AlDetenerLaCopia_LaVentanaNoCambiaDeTamano()
    {
        // 3.1.6: «Detener» NO cambia el tamaño ni la vista de la ventana. Esta prueba fijaba lo contrario (3.1.4),
        // que es justo lo que el usuario reportó: al detener, la ventana se encogía.
        var detener = Bloque(Codigo("MainForm.Queue.cs"), "private void StopTransfer()", "    private ");
        Assert.DoesNotContain("ShrinkToCopyMinimum()", detener);
        Assert.DoesNotContain("ApplyCompactView(", detener);
    }

    [Fact]
    public void AlDetenerLaCopia_LaVentanaVaALaBandeja()
    {
        // 3.1.7 (sustituye a la prueba de 3.1.6, que pedía lo contrario): al DETENER, la ventana se va a la
        // bandeja junto al reloj, como antes, y ParkWindowAfterCopy solo esconde la ventana (no reduce nada).
        var archivar = Bloque(Codigo("MainForm.Queue.cs"), "private void ArchiveFinishedList(", "    private ");
        Assert.Contains("        ParkWindowAfterCopy();", archivar);
        Assert.DoesNotContain("if (!force) ParkWindowAfterCopy();", archivar);
    }

    [Fact]
    public void RestaurarVentana_NoExpandeSalvoPeticionDeLaBandeja()
    {
        // 3.1.4: RestoreWindow hacía la expansión a la vista completa en CUALQUIER llamada. StartTransfer reducía la
        // ventana y luego RestoreWindow la volvía a la vista completa: el salto que reportó el usuario.
        var queue = Codigo("MainForm.Queue.cs");
        var cabecera = Bloque(queue, "private void RestoreWindow(", "if (!ShowInTaskbar) ShowInTaskbar = true;");
        Assert.Contains("bool expandirSinCopias = false", cabecera);
        Assert.Contains("if (expandirSinCopias && _windowFollowsCopies && !AnyEngineRunning", queue);
    }

    [Fact]
    public void BandejaPideLaVistaCompleta_ElResto_NoLaPide()
    {
        var ajustes = Codigo("MainForm.Ajustes.cs");
        Assert.Contains("_tray.DoubleClick += (_, _) => RestoreWindow(expandirSinCopias: true);", ajustes);
        Assert.Contains("if (e.Button == MouseButtons.Left) RestoreWindow(expandirSinCopias: true);", ajustes);
        Assert.Contains("(_, _) => RestoreWindow(expandirSinCopias: true));", ajustes);

        var queue = Codigo("MainForm.Queue.cs");
        var iconosDeTrabajo = Bloque(queue, "icon.MouseClick += (_, e) =>", "_jobTrays[list.Id] = icon;");
        Assert.Contains("RestoreWindow(expandirSinCopias: true);", iconosDeTrabajo);
        Assert.DoesNotContain("                    RestoreWindow();", iconosDeTrabajo);
    }
}
