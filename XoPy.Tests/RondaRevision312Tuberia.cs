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
            Conflict = ConflictPolicy.Overwrite,
            CopyLockedFiles = true,
            SecureDeletePasses = 3,
            Engine = CopyEngineKind.Managed,
            ExtraDestinations = new List<string> { @"D:\no-guardado", @"E:\guardado" },
        };

        var quitados = Ipc.SaneaPeticionTuberia(peticion, new[] { @"e:\GUARDADO" });

        Assert.Equal(ConflictPolicy.Ask, peticion.Conflict);
        Assert.False(peticion.CopyLockedFiles);
        Assert.Null(peticion.SecureDeletePasses);
        Assert.Null(peticion.Engine);
        Assert.Equal(new[] { @"E:\guardado" }, peticion.ExtraDestinations);
        Assert.Contains("archivos bloqueados", quitados);
        Assert.Contains("conflicto Overwrite (pasa a Preguntar)", quitados);
        Assert.Contains("borrado seguro", quitados);
        Assert.Contains("motor", quitados);
        Assert.Contains("destinos extra no guardados", quitados);
    }

    [Theory]
    [InlineData(ConflictPolicy.Overwrite)]
    [InlineData(ConflictPolicy.OverwriteOlder)]
    [InlineData(ConflictPolicy.OverwriteSmaller)]
    public void Tuberia_SobrescribirNoPasaSinPreguntar(ConflictPolicy sobrescribir)
    {
        // AUDITORÍA 3.1.3 (punto 1): antes sobrescribir pasaba tal cual por la tubería. Ahora se degrada a Preguntar.
        var peticion = new StartupRequest
        {
            Operation = OperationType.Move,
            Destination = @"D:\destino",
            Conflict = sobrescribir,
            Paths = new List<string> { @"C:\origen\a.bin" },
        };

        var quitados = Ipc.SaneaPeticionTuberia(peticion, Array.Empty<string>());

        Assert.Equal(ConflictPolicy.Ask, peticion.Conflict);
        Assert.Contains($"conflicto {sobrescribir} (pasa a Preguntar)", quitados);
        Assert.Equal(OperationType.Move, peticion.Operation);
        Assert.Equal(@"D:\destino", peticion.Destination);
    }

    [Theory]
    [InlineData(ConflictPolicy.Ask)]
    [InlineData(ConflictPolicy.Skip)]
    [InlineData(ConflictPolicy.Rename)]
    public void Tuberia_ConservaLasPoliticasSeguras(ConflictPolicy segura)
    {
        // Preguntar, Saltar y Renombrar no sobrescriben nada: se conservan. (Antes Preguntar y Saltar se quitaban,
        // y el proceso elevado usaba su ajuste guardado, que puede ser «sobrescribir».)
        var peticion = new StartupRequest
        {
            Operation = OperationType.Copy,
            Destination = @"D:\destino",
            Conflict = segura,
            Paths = new List<string> { @"C:\origen\a.bin" },
        };

        var quitados = Ipc.SaneaPeticionTuberia(peticion, Array.Empty<string>());

        Assert.Equal(segura, peticion.Conflict);
        Assert.DoesNotContain(quitados, m => m.StartsWith("conflicto", StringComparison.Ordinal));
        Assert.Equal(OperationType.Copy, peticion.Operation);
        Assert.Equal(OperationType.Move, peticion.Operation);
        Assert.Equal(@"D:\destino", peticion.Destination);
    }
}
