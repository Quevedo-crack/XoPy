using System.IO;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.2.5 (corrección): MaxActiveJobs limita todas las copias, y una lista en pausa no ocupa plaza.
/// </summary>
public sealed class RondaRevision325Limite
{
    [Fact]
    public void ConDosPlazas_LaTerceraListaEspera()
    {
        Assert.True(LimiteDeCopias.HayHueco(0, 2));
        Assert.True(LimiteDeCopias.HayHueco(1, 2));
        Assert.False(LimiteDeCopias.HayHueco(2, 2));
        Assert.False(LimiteDeCopias.HayHueco(3, 2));
    }

    [Fact]
    public void ValorFueraDeRango_SeAjusta()
    {
        Assert.Equal(1, LimiteDeCopias.Efectivo(0));
        Assert.Equal(1, LimiteDeCopias.Efectivo(-5));
        Assert.Equal(32, LimiteDeCopias.Efectivo(99));
        Assert.False(LimiteDeCopias.HayHueco(1, 0));   // con 0 en Preferencias, el mínimo es 1
        Assert.True(LimiteDeCopias.HayHueco(0, 0));
    }

    [Fact]
    public void Arranque_PasaPorElLimiteEnTodosLosCaminos()
    {
        // Copiar, «Copiar a la vez», Reanudar y el arranque automático comparten la misma puerta.
        var codigo = LeerQueue();
        Assert.Contains("LimiteDeCopias.HayHueco(copiando, _settings.MaxActiveJobs)", codigo);
        Assert.Contains("LimiteDeCopias.HayHueco(CopiasQueOcupanPlaza(), _settings.MaxActiveJobs)", codigo);
    }

    [Fact]
    public void ListaEnPausa_NoOcupaPlaza()
    {
        var codigo = LeerQueue();
        Assert.Contains("RunningLists().Count(list => !EngineOf(list).IsPaused)", codigo);
    }

    private static string LeerQueue()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "XoPy", "MainForm.Queue.cs"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "XoPy", "MainForm.Queue.cs")).Replace("\r\n", "\n");
    }
}
