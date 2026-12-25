using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// RONDA 3.1.7.
/// (a) Textos de bandeja: un único formato para todas las copias («XoPy — copia N: P %», con «· en pausa»).
/// (b) Ventana: al pasar de maximizada a compacta, la ventana se coloca en una sola operación (sin el tamaño
///     grande intermedio). Al iniciar una copia sale ya pequeña. Al detener va a la bandeja sin encogerse.
/// (c) Lista de copia: desplegar o plegar carpetas conserva la vista (no salta al inicio) en todos los modos.
/// (d) Detener: una parada del usuario no vuelve a poner en marcha la lista.
/// Las pruebas de texto y de orden de código fijan el comportamiento; las de ventana usan una ventana real (STA).
/// </summary>
public sealed class RondaRevision317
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

    private static void EnStaThread(Action accion)
    {
        Exception? error = null;
        var hilo = new Thread(() =>
        {
            try { accion(); }
            catch (Exception ex) { error = ex; }
        });
        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
        hilo.Join();
        if (error is not null) throw new InvalidOperationException("La prueba de ventana falló", error);
    }

    // ───────────── (a) Textos de bandeja ─────────────

    [Theory]
    [InlineData(1, 0, true, "XoPy — copia 1: 0 % · en pausa")]
    [InlineData(2, 1, true, "XoPy — copia 2: 1 % · en pausa")]
    [InlineData(1, 45, false, "XoPy — copia 1: 45 %")]
    [InlineData(3, 100, false, "XoPy — copia 3: 100 %")]
    public void TextoDeBandeja_TieneUnSoloFormato(int numero, int porcentaje, bool enPausa, string esperado)
    {
        Assert.Equal(esperado, TextosBandeja.Copia(numero, porcentaje, enPausa));
    }

    [Fact]
    public void TextoDeBandeja_NuncaPasaDelLimiteDeWindows()
    {
        var largo = TextosBandeja.Recortar(new string('x', 200));
        Assert.True(largo.Length <= TextosBandeja.LimiteTexto, "El texto de la bandeja pasa del límite de Windows.");
        Assert.EndsWith("…", largo);
    }

    [Fact]
    public void TodosLosTextosDeBandejaPasanPorLaMismaFuncion()
    {
        var queue = Codigo("MainForm.Queue.cs");
        Assert.DoesNotContain("(en pausa)", queue);
        Assert.Contains("TextosBandeja.Copia(JobNumberOf(first.List), first.Percent, first.Paused)", queue);
        Assert.Contains("icon.Text = TextosBandeja.Copia(number, percent, paused);", queue);
    }

    // ───────────── (b) Ventana ─────────────

    [Fact]
    public void SalirDeMaximizada_SeColocaEnUnaSolaOperacion()
    {
        // Antes: WindowState = Normal (aparecía el tamaño grande) y luego Bounds (encogía). Ahora la
        // ventana cambia de estado y de rectángulo en la misma llamada a SetWindowPlacement.
        var forma = Codigo("MainForm.cs");
        var bloque = Bloque(forma, "private void ApplyCompactView(", "        // Ya en ventana normal y con los topes puestos");
        Assert.Contains("VentanaNativa.PasarANormalEn(Handle, bandaDesdeMaximizada)", bloque);
    }

    [Fact]
    public void IniciarCopiaMaximizada_CalculaLaBandaFinalAntesDeMostrarla()
    {
        var queue = Codigo("MainForm.Queue.cs");
        var bloque = Bloque(queue, "private void ShrinkToCopyMinimum()", "    /// <summary>");
        var calcula = bloque.IndexOf("ClampToWorkArea(new Rectangle(", StringComparison.Ordinal);
        var coloca = bloque.IndexOf("ApplyCompactView(true, persist: false, destino)", StringComparison.Ordinal);
        Assert.True(calcula >= 0, "ShrinkToCopyMinimum no calcula la banda final de una ventana maximizada.");
        Assert.True(coloca > calcula, "La banda final debe pasarse a ApplyCompactView, no estrecharse después.");
        Assert.DoesNotContain("Bounds = new Rectangle(Left, Top, CompactMinimumWidth()", bloque);
    }

    [Fact]
    public void IniciarCopia_SeReduceAntesDeMostrarla()
    {
        var bloque = Bloque(Codigo("MainForm.Queue.cs"), "var estabaALaVista = Visible", "ExpandAll(false);");
        Assert.True(bloque.IndexOf("ShrinkToCopyMinimum()", StringComparison.Ordinal)
                    < bloque.IndexOf("RestoreWindow()", StringComparison.Ordinal));
    }

    [Fact]
    public void Detener_NoReduceLaVentana()
    {
        var detener = Bloque(Codigo("MainForm.Queue.cs"), "private void StopTransfer()", "    private ");
        Assert.DoesNotContain("ShrinkToCopyMinimum()", detener);
        Assert.DoesNotContain("ApplyCompactView(", detener);
    }

    [Fact]
    public void VentanaMaximizadaPasaAEstadoNormalConLaBanda_Real()
    {
        // Prueba real de ventana (Windows): una ventana maximizada pasa a normal con el rectángulo pedido,
        // y ese rectángulo queda tal cual (no el de la pantalla).
        EnStaThread(() =>
        {
            using var forma = new Form { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(100, 100, 800, 600) };
            forma.Show();
            forma.WindowState = FormWindowState.Maximized;
            Application.DoEvents();
            Assert.Equal(FormWindowState.Maximized, forma.WindowState);

            var banda = new Rectangle(200, 50, 560, 180);
            var ok = VentanaNativa.PasarANormalEn(forma.Handle, banda);
            Application.DoEvents();

            Assert.True(ok, "SetWindowPlacement no pudo cambiar la ventana maximizada.");
            Assert.Equal(FormWindowState.Normal, forma.WindowState);
            Assert.Equal(banda, forma.Bounds);
        });
    }

    [Fact]
    public void VentanaOculta_NoSeToca()
    {
        EnStaThread(() =>
        {
            using var forma = new Form();
            Assert.False(VentanaNativa.PasarANormalEn(forma.Handle, new Rectangle(0, 0, 100, 100)),
                "Una ventana oculta no debe tocarse por la vía nativa.");
        });
    }

    [Fact]
    public void AlDetenerLaCopia_LaVentanaVaALaBandeja()
    {
        var archivar = Bloque(Codigo("MainForm.Queue.cs"), "private void ArchiveFinishedList(", "    private ");
        Assert.Contains("        ParkWindowAfterCopy();", archivar);
        Assert.DoesNotContain("if (!force) ParkWindowAfterCopy();", archivar);
    }

    // ───────────── (c) Lista de copia: desplegar sin saltar ─────────────

    [Fact]
    public void DesplegarOPlegar_ConservaLaVistaEnTodosLosModos()
    {
        var queue = Codigo("MainForm.Queue.cs");
        // Flecha, tramo, selección y «Expandir todo» pasan TODOS por la reconstrucción que conserva la fila visible.
        Assert.DoesNotContain("        if (!TryPatchRows()) RebuildRows();", queue);
        var enSitu = Bloque(queue, "private void RebuildRowsInPlace()", "    /// <summary>Cuántas veces");
        Assert.Contains("RebuildRowsPreservingTopItem()", enSitu);
        Assert.DoesNotContain("TryPatchRows()) RebuildRows()", enSitu);

        var seleccion = Bloque(queue, "private void ToggleSelectedFolders()", "    private void ExpandAll(");
        Assert.DoesNotContain("RebuildRows();", seleccion);
        Assert.Contains("RebuildRowsPreservingTopItem()", seleccion);

        var todo = Bloque(queue, "private void ExpandAll(bool expand)", "    private void MoveSelected(");
        Assert.DoesNotContain("RebuildRows();", todo);
        Assert.Contains("RebuildRowsPreservingTopItem()", todo);
    }

    [Fact]
    public void ReordenarPorTamano_SigueConservandoLaVista()
    {
        // La ordenación (cualquier modo) termina en RebuildRows(): no cambia la regla de la vista,
        // que se reconstruye con la posición de la fila visible (no con el número de fila).
        var sort = Bloque(Codigo("MainForm.Queue.cs"), "private void SortQueue(", "    private void InvertCurrentSort(");
        Assert.Contains("RebuildRows();", sort);
        var rebuild = Bloque(Codigo("MainForm.Queue.cs"), "private void RebuildRows(Guid? keepVisible, bool preserveTopItem)", "    private void RebuildRowsCore(");
        Assert.Contains("RebuildRowsCore(keepVisible, preserveTopItem)", rebuild);
    }

    // ───────────── (d) Detener no vuelve a iniciar la copia ─────────────

    [Fact]
    public void ParadaDelUsuario_NoRelanzaLaListaComoSeguimiento()
    {
        var fin = Codigo("MainForm.Queue.cs");
        Assert.Contains("if (!laParoElUsuario && failed == 0 && cancelled == 0 && finishedItems.Any(", fin);
        // «laParoElUsuario» se lee ANTES del bloque de seguimiento (si no, siempre valdría falso).
        var posParada = fin.IndexOf("var laParoElUsuario = _stoppedByUser.Remove(", StringComparison.Ordinal);
        var posSeguimiento = fin.IndexOf("if (!laParoElUsuario && failed == 0", StringComparison.Ordinal);
        Assert.True(posParada >= 0 && posSeguimiento > posParada);
    }

    [Fact]
    public void ParadaDelUsuario_NoVuelveAArrancarLaCopiaDetenida()
    {
        // La lista detenida se queda parada: el único camino que la pone en marcha es «Reanudar» (ResumeStoppedList).
        var fin = Codigo("MainForm.Queue.cs");
        var seguimiento = Bloque(fin, "if (TakeFollowUp(finishedList) is { } followUp)", "// ═══ LA COPIA TERMINADA SE GUARDA");
        Assert.Contains("StartTransfer(followUp, automatica: true);", seguimiento);
        Assert.Contains("!laParoElUsuario", seguimiento);
    }
}
