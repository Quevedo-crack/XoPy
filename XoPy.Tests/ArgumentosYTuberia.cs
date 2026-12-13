using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Escapado de argumentos para lanzar procesos con «runas» (reenvío elevado, script al terminar).</summary>
public class ArgumentosWindows
{
    [Theory]
    [InlineData(@"D:\Datos\", @"""D:\Datos\\""")]
    [InlineData(@"a""b", @"""a\""b""")]
    [InlineData("", @"""""")]
    [InlineData(@"C:\Mi carpeta\", @"""C:\Mi carpeta\\""")]
    public void QuoteWindowsArgument_EscapaComoCommandLineToArgvW(string entrada, string esperado)
    {
        Assert.Equal(esperado, Program.QuoteWindowsArgument(entrada));
    }
}

/// <summary>
/// Qué órdenes puede mandar un proceso sin elevar a la instancia elevada por la tubería. Un rechazo aquí
/// evita que el cliente pida UAC para ejecutarlas.
/// </summary>
public class PeticionesDeLaTuberia
{
    [Fact]
    public void Borrar_NoSeAceptaPorLaTuberia()
    {
        Assert.True(Ipc.EsPeticionPeligrosa(new StartupRequest { Operation = OperationType.Delete }));
    }

    [Fact]
    public void ScriptAlTerminar_NoSeAceptaPorLaTuberia()
    {
        Assert.True(Ipc.EsPeticionPeligrosa(new StartupRequest { CompletionScript = @"C:\Scripts\fin.ps1" }));
    }

    [Theory]
    [InlineData("--install-hooks")]
    [InlineData("--self-test-motor")]
    [InlineData("--screenshot")]
    [InlineData("--delete")]
    [InlineData("--script")]
    public void InterruptoresPeligrososEnLosArgumentosCrudos(string argumento)
    {
        // La ventana aparte reenvía los argumentos crudos a un proceso hijo elevado: también se revisan.
        var request = new StartupRequest();
        request.RawArgs.Add(argumento);
        Assert.True(Ipc.EsPeticionPeligrosa(request));
    }

    [Fact]
    public void CopiaNormal_SeAcepta()
    {
        var request = new StartupRequest { Operation = OperationType.Copy };
        request.Paths.Add(@"C:\origen\a.bin");
        request.RawArgs.Add("--copy");
        request.RawArgs.Add(@"C:\origen\a.bin");
        Assert.False(Ipc.EsPeticionPeligrosa(request));
    }
}
