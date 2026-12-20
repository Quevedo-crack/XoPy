using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>P1 (2): lo que llega por la tubería no puede imponer opciones peligrosas.</summary>
public class RondaRevision312Tuberia
{
    [Fact]
    public void Tuberia_NoAceptaOpcionesPeligrosas()
    {
        var peticion = new StartupRequest
        {
            Operation = OperationType.Copy,
            Conflict = ConflictPolicy.Skip,
            CopyLockedFiles = true,
            SecureDeletePasses = 3,
            Engine = CopyEngineKind.Managed,
            ExtraDestinations = new List<string> { @"D:\no-guardado", @"E:\guardado" },
        };

        var quitados = Ipc.SaneaPeticionTuberia(peticion, new[] { @"e:\GUARDADO" });

        Assert.Null(peticion.Conflict);
        Assert.False(peticion.CopyLockedFiles);
        Assert.Null(peticion.SecureDeletePasses);
        Assert.Null(peticion.Engine);
        Assert.Equal(new[] { @"E:\guardado" }, peticion.ExtraDestinations);
        Assert.Contains("archivos bloqueados", quitados);
        Assert.Contains("borrado seguro", quitados);
        Assert.Contains("motor", quitados);
        Assert.Contains("destinos extra no guardados", quitados);
    }

    [Fact]
    public void Tuberia_ConservaLoNormalDeLaInstanciaNormal()
    {
        // Copiar/sobrescribir/mover con destino son peticiones normales: no se tocan.
        var peticion = new StartupRequest
        {
            Operation = OperationType.Move,
            Destination = @"D:\destino",
            Conflict = ConflictPolicy.Overwrite,
            Paths = new List<string> { @"C:\origen\a.bin" },
        };

        var quitados = Ipc.SaneaPeticionTuberia(peticion, Array.Empty<string>());

        Assert.Empty(quitados);
        Assert.Equal(ConflictPolicy.Overwrite, peticion.Conflict);
        Assert.Equal(OperationType.Move, peticion.Operation);
        Assert.Equal(@"D:\destino", peticion.Destination);
    }
}
