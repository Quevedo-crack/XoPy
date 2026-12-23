using System.IO;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3 (arrastre desde el Explorador hacia XoPy elevado). Esto NO demuestra que el arrastre funcione:
/// eso solo se prueba con un arrastre físico en Windows. Vigila que el diagnóstico del filtro UIPI siga registrando
/// los resultados de ChangeWindowMessageFilterEx y que ningún fallo se trague en silencio.
/// </summary>
public sealed class RondaRevision313Arrastre
{
    private static string Leer(string nombre)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "XoPy", nombre))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "XoPy", nombre));
    }

    [Fact]
    public void FiltroUipi_RegistraCadaResultado()
    {
        var seguridad = Leer("MainForm.Seguridad.cs");
        Assert.Contains("if (!ChangeWindowMessageFilterEx(hwnd, mensaje, MSGFLT_ALLOW, IntPtr.Zero))", seguridad);
        Assert.Contains("Arrastre UIPI: ventana OLE del hilo=", seguridad);

        var queue = Leer("MainForm.Queue.cs");
        Assert.Contains("Arrastre UIPI: no se aplicó el filtro", queue);
        Assert.DoesNotContain("ChangeWindowMessageFilterEx(hwnd, mensaje, MSGFLT_ALLOW, IntPtr.Zero);\n        }\n        catch { }", queue);
    }
}
