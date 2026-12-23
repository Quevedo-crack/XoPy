using System.IO;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3 (punto 2). Vigila que la instalación silenciosa compruebe la carpeta /DIR en InitializeSetup
/// (y no solo en PrepareToInstall, cuyo mensaje cuelga /VERYSILENT). El comportamiento real lo prueba el caso C de
/// herramientas/probar-instalador.ps1 en CI con el instalador compilado.
/// </summary>
public sealed class RondaRevision313Instalador
{
    private static string LeerIss()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "installer", "XoPy.iss"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "installer", "XoPy.iss"));
    }

    [Fact]
    public void InitializeSetup_ComruebaLaCarpetaDelParametroEnSilencio()
    {
        var iss = LeerIss();
        Assert.Contains("function InitializeSetup(): Boolean;", iss);
        Assert.Contains("if WizardSilent() then", iss);
        Assert.Contains("Dir := DirDeParametro();", iss);
        Assert.Contains("if (Dir <> '') and (not DirEsSegura(Dir) or not CarpetaSegura(Dir)) then", iss);
        Assert.Contains("Result := False;", iss);
    }
}
