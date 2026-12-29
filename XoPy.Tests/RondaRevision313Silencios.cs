using System;
using System.IO;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 17 (primera tanda): los fallos de borrado y de atributos de datos NO se tragan en silencio,
/// y el registro acepta cualquier excepción sin lanzar. El resto de catch vacíos y de esperas se revisa por módulos
/// en rondas siguientes (ver CHANGELOG/informe).
/// </summary>
public sealed class RondaRevision313Silencios
{
    private static string CodigoDeCopyEngine()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "XoPy", "CopyEngine.cs"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "XoPy", "CopyEngine.cs"));
    }

    [Fact]
    public void Anotar_NuncaLanza_AunqueElErrorSeaRaro()
    {
        // El registro es un testigo: no puede convertir un fallo en otro.
        FileLog.Anotar("prueba", new InvalidOperationException("error de prueba"));
        FileLog.Anotar("prueba sin mensaje", new Exception(string.Empty));
        Assert.True(true);
    }

    [Fact]
    public void BorrarCarpetaDelOrigen_FalloSeAnota_NoSeIgnora()
    {
        var codigo = CodigoDeCopyEngine();
        Assert.Contains("try { Directory.Delete(directory, false); } catch (Exception errorAnotado)", codigo);
        Assert.DoesNotContain("try { Directory.Delete(directory, false); } catch { }", codigo);
    }

    [Fact]
    public void RestaurarAtributos_FalloSeAnota_NoSeIgnora()
    {
        var codigo = CodigoDeCopyEngine();
        Assert.Contains("restaurar atributos tras mover", codigo);
        Assert.Contains("restaurar atributos del destino copiado", codigo);
    }

    [Fact]
    public void EsperaDelLimitador_SeCancela()
    {
        // La espera del limitador despierta al cancelar (WaitHandle del token) y no es un Sleep ciego.
        var codigo = CodigoDeCopyEngine();
        Assert.Contains("token.WaitHandle.WaitOne(trozo);", codigo);
        Assert.Contains("token.ThrowIfCancellationRequested();", codigo);
        Assert.DoesNotContain("if (wait > 0) Thread.Sleep(wait);", codigo);
    }
}
