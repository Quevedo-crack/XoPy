using System;
using System.IO;
using System.Linq;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.4, punto 1 de 3.1.3 (permisos del cliente de la tubería). La instancia elevada no debe usar, por orden
/// de un cliente, rutas NO protegidas que ese cliente no podría usar por sí mismo. La decisión es una función
/// pura (DenegarRutasNoPermitidas) y la comprobación real se hace con RunAsClient (Windows).
/// </summary>
public sealed class RondaRevision314Permisos
{
    private static string Codigo(string nombre)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "XoPy"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "XoPy", nombre)).Replace("\r\n", "\n");
    }

    private static readonly Func<string, bool> NoProtegida = _ => false;
    private static readonly Func<string, bool> Protegida = ruta => ruta.StartsWith(@"C:\Windows", StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void DestinoNoProtegidoSinEscritura_SeDeniega()
    {
        var peticion = new StartupRequest { Paths = { @"D:\origen\a.txt" }, Destination = @"D:\ajena" };
        var denegada = IpcServer.DenegarRutasNoPermitidas(peticion, _ => true, ruta => ruta != @"D:\ajena", NoProtegida);
        Assert.Equal(@"D:\ajena", denegada);
    }

    [Fact]
    public void DestinoProtegido_NoLoDecideEstaCapa()
    {
        // Las rutas protegidas tienen su confirmación en la ventana elevada: aquí no se deniegan.
        var peticion = new StartupRequest { Paths = { @"D:\origen\a.txt" }, Destination = @"C:\Windows\Temp" };
        var denegada = IpcServer.DenegarRutasNoPermitidas(peticion, _ => true, _ => false, Protegida);
        Assert.Null(denegada);
    }

    [Fact]
    public void OrigenNoLegible_SeDeniega()
    {
        var peticion = new StartupRequest { Paths = { @"D:\ajeno\secreto.txt" }, Destination = @"D:\mio" };
        var denegada = IpcServer.DenegarRutasNoPermitidas(peticion, ruta => ruta != @"D:\ajeno\secreto.txt", _ => true, NoProtegida);
        Assert.Equal(@"D:\ajeno\secreto.txt", denegada);
    }

    [Fact]
    public void Mover_SinEscrituraEnElOrigen_SeDeniega()
    {
        var peticion = new StartupRequest
        {
            Operation = OperationType.Move,
            Paths = { @"D:\ajena\a.txt" },
            Destination = @"D:\mio"
        };
        var denegada = IpcServer.DenegarRutasNoPermitidas(peticion, _ => true, ruta => ruta != @"D:\ajena", NoProtegida);
        Assert.Equal(@"D:\ajena\a.txt", denegada);
    }

    [Fact]
    public void TodoPermitido_NoDeniega()
    {
        var peticion = new StartupRequest
        {
            Paths = { @"D:\origen\a.txt" },
            Destination = @"D:\mio",
            ExtraDestinations = { @"E:\copias" }
        };
        Assert.Null(IpcServer.DenegarRutasNoPermitidas(peticion, _ => true, _ => true, NoProtegida));
    }

    [Fact]
    public void ExtraNoPermitido_SeDeniega()
    {
        var peticion = new StartupRequest { Paths = { @"D:\origen\a.txt" }, Destination = @"D:\mio", ExtraDestinations = { @"E:\ajena" } };
        var denegada = IpcServer.DenegarRutasNoPermitidas(peticion, _ => true, ruta => ruta != @"E:\ajena", NoProtegida);
        Assert.Equal(@"E:\ajena", denegada);
    }

    [Fact]
    public void ElServidor_ComruebaAntesDeRegistrarYDeActuar()
    {
        var ipc = Codigo("Ipc.cs");
        var comprobacion = ipc.IndexOf("ComprobarComoCliente(server, request)", StringComparison.Ordinal);
        var registro = ipc.IndexOf("IDEMPOTENCIA (C-08)", StringComparison.Ordinal);
        var ejecucion = ipc.IndexOf("form.HandleExternalRequest(request)", StringComparison.Ordinal);
        Assert.True(comprobacion > 0, "El servidor no comprueba los permisos del cliente.");
        Assert.True(comprobacion < registro, "La comprobación va después de registrar la petición.");
        Assert.True(comprobacion < ejecucion, "La comprobación va después de actuar.");
    }

    [Fact]
    public void ComprobacionReal_SeHaceConLaIdentidadDelCliente()
    {
        var ipc = Codigo("Ipc.cs");
        var inicio = ipc.IndexOf("internal static string? ComprobarComoCliente", StringComparison.Ordinal);
        Assert.True(inicio >= 0, "No existe ComprobarComoCliente.");
        var fin = ipc.IndexOf("\n    }\n", inicio, StringComparison.Ordinal);
        Assert.True(fin > inicio, "No se encuentra el final de ComprobarComoCliente.");
        var cuerpo = ipc.Substring(inicio, fin - inicio);
        Assert.Contains("RunAsClient(", cuerpo);
        Assert.Contains("return request.Destination ?? string.Empty;", cuerpo); // ante un fallo, se deniega
    }
}
