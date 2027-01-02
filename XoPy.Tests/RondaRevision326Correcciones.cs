using System.IO;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.2.6 (revisión de Antigravity sobre 3.2.5): una prueba por corrección. Las de comportamiento ejecutan
/// la función; las de código comprueban que el cambio está en el sitio donde debe estar.
/// </summary>
public sealed class RondaRevision326Correcciones
{
    [Fact]
    public void RutaRelativaAUnidad_NoSeConvierteEnUnc()
    {
        // «Z:archivo» es relativa a la unidad: antes salía «\\servidor\recursoarchivo».
        Assert.Equal(@"Z:archivo.txt", RutasDeRed.ParaElevado(@"Z:archivo.txt"));
    }

    [Fact]
    public void CopiaNativa_UsaNoBufferingConReintento()
    {
        var codigo = Leer("CopyEngine.cs");
        Assert.Contains("NativeMethods.CopyFileNoBuffering", codigo);
        Assert.Contains("error == 87", codigo);                   // ERROR_INVALID_PARAMETER → reintento sin flag
        Assert.Contains("public const uint CopyFileNoBuffering = 0x00001000;", codigo);
    }

    [Fact]
    public void SaltarElemento_LeeLaListaBajoElBloqueo()
    {
        var codigo = Leer("CopyEngine.cs");
        Assert.Contains("lock (_queueLock) return SkipCurrentCore(objetivo);", codigo);
    }

    [Fact]
    public void Comparacion_UsaBuferesDelPool()
    {
        var codigo = Leer("CopyEngine.cs");
        Assert.Contains("ArrayPool<byte>.Shared.Rent(128 * 1024)", codigo);
        Assert.Contains("ArrayPool<byte>.Shared.Return(bufferA)", codigo);
    }

    [Fact]
    public void Taskbar_LiberaElIconoGestionadoYNoRecreaSinCambios()
    {
        var codigo = Leer("Taskbar.cs");
        Assert.Contains("previousObj?.Dispose();", codigo);
        Assert.Contains("if (firma == _overlayFirma && _overlayIconObj is not null) return;", codigo);
    }

    [Fact]
    public void LockFinder_LiberaElProceso()
    {
        Assert.Contains("using var proceso = Process.GetProcessById(pid);", Leer("LockFinder.cs"));
    }

    [Fact]
    public void GancheDeCtrlV_NoSeActivaConAltGr()
    {
        var codigo = Leer("ShellPasteHook.cs");
        Assert.Contains("GetAsyncKeyState(0x12)", codigo);
        Assert.Contains("&& !alt;", codigo);
    }

    [Fact]
    public void Instalador_MoverConCopiaEntreDiscos()
    {
        var iss = LeerRaiz("installer", "XoPy.iss");
        Assert.Contains("MoveFileEx(AppDir + '\\unins000.exe', TempOld, $2);", iss);
        Assert.Contains("MoveFileEx(DllPath + '.old', TempOld, $2)", iss);
    }

    [Fact]
    public void ComprobacionDeCarpeta_MascarasConEscrituraGenerica_YSinEntrarEnUniones()
    {
        var ps = LeerRaiz("installer", "comprobar-carpeta.ps1");
        Assert.Contains("$GENERIC_WRITE = 0x40000000", ps);
        Assert.Contains("-bor $GENERIC_WRITE", ps);
        Assert.Contains("-not ($hijo.Attributes -band [System.IO.FileAttributes]::ReparsePoint)", ps);
    }

    [Fact]
    public void ExtensionDelExplorador_BufferDeRutaYBitmapSeguros()
    {
        var cpp = LeerRaiz("ShellExtension", "XoPyShell.cpp");
        Assert.Contains("DragQueryFileW(drop, i, nullptr, 0)", cpp);     // búfer del tamaño exacto
        Assert.Contains("std::call_once(once", cpp);                       // bitmap inicializado una vez
        Assert.Contains("DeleteObject(g_menuBitmap)", cpp);                // liberado al descargar
        Assert.Contains("if (FAILED(hr)) DeleteFileW(list.c_str());", cpp); // temporal huérfano
    }

    [Fact]
    public void VentanaDesdeElExplorador_SeReduceAntesDeAvisos()
    {
        var ajustes = Leer("MainForm.Ajustes.cs");
        var reducir = ajustes.IndexOf("ShrinkToCopyMinimum()", StringComparison.Ordinal);
        var pegar = ajustes.IndexOf("await HandleExternalFiles(files, destination, move, isPaste: true", StringComparison.Ordinal);
        Assert.True(reducir >= 0 && pegar > reducir, "La ventana debe reducirse antes de HandleExternalFiles.");
    }

    [Fact]
    public void CopiaConVentanaOculta_SeReduceAunqueElModoSeaVistaCompleta()
    {
        Assert.Contains("if (traeTrabajo && (quiereReducida || !Visible))", Leer("MainForm.Arranque.cs"));
    }

    [Fact]
    public void NoSeMaximizaConUnaCopiaEnMarcha()
    {
        Assert.Contains("!(_windowFollowsCopies && AnyEngineRunning)", Leer("MainForm.Queue.cs"));
    }

    [Fact]
    public void RepintadoDeLaVistaCompacta_VaAlFinal()
    {
        var codigo = Leer("MainForm.cs");
        var inicio = codigo.IndexOf("private void ApplyCompactViewCore(", StringComparison.Ordinal);
        var fin = codigo.IndexOf("REPINTADO AL FINAL", inicio, StringComparison.Ordinal);
        Assert.True(inicio >= 0 && fin > inicio, "El repintado debe estar al final de ApplyCompactViewCore.");
        Assert.DoesNotContain("try { _rootLayout.Invalidate(true); Invalidate(true); Update(); }", codigo);
    }

    private static string Leer(string nombre) => LeerRaiz("XoPy", nombre);

    private static string LeerRaiz(params string[] partes)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "XoPy"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir!.FullName }.Concat(partes).ToArray())).Replace("\r\n", "\n");
    }
}
