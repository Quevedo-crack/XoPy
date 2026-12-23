using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 2: el predicado de ACL del instalador usa las constantes de .NET
/// (InheritOnly = 2), no la máscara 0x8. Se prueba con PowerShell REAL cargando installer/reglas-acl.ps1.
/// </summary>
public sealed class RondaRevision313Acl : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-r313-acl-" + Guid.NewGuid().ToString("N")[..8]);

    public RondaRevision313Acl() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private static string RaizDelRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "installer", "reglas-acl.ps1")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string Powershell(string script)
    {
        var codificado = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + codificado)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var proceso = Process.Start(info)!;
        var salida = proceso.StandardOutput.ReadToEnd();
        var error = proceso.StandardError.ReadToEnd();
        proceso.WaitForExit(60000);
        Assert.True(proceso.ExitCode == 0, "PowerShell falló: " + error);
        return salida;
    }

    private string Predicado() => Path.Combine(RaizDelRepo(), "installer", "reglas-acl.ps1");

    [Theory]
    [InlineData(0, true)]   // None: se aplica al objeto y a los hijos.
    [InlineData(1, true)]   // NoPropagateInherit: se aplica al objeto; no se transmite.
    [InlineData(2, false)]  // InheritOnly: NO se aplica al objeto; solo a los hijos.
    [InlineData(3, false)]  // InheritOnly | NoPropagateInherit: tampoco al objeto.
    public void Acl_PredicadoSegunPropagationFlags(int valor, bool aplicaAlObjeto)
    {
        var salida = Powershell($". '{Predicado()}'; if (Regla-AplicaAlObjeto ([System.Security.AccessControl.PropagationFlags]{valor})) {{ 'SI' }} else {{ 'NO' }}");
        Assert.Equal(aplicaAlObjeto ? "SI" : "NO", salida.Trim());
    }

    [Fact]
    public void Acl_ReglaSoloHerenciaRealNoSeAplicaAlDirectorioYSiASuHijo()
    {
        // Carpeta padre con una regla EXPLÍCITA «solo herencia» para Todos (lectura). El hijo la hereda.
        var padre = Path.Combine(_root, "padre");
        Directory.CreateDirectory(padre);
        var hijo = Path.Combine(padre, "hijo");
        Directory.CreateDirectory(hijo);
        var todos = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var acl = new DirectoryInfo(padre).GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(todos, FileSystemRights.ReadData,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.InheritOnly, AccessControlType.Allow));
        new DirectoryInfo(padre).SetAccessControl(acl);

        // La identidad de una regla leída suele venir como NOMBRE («Everyone»): se compara por SID traducido.
        var salida = Powershell(
            $". '{Predicado()}'; " +
            $"$a = (New-Object System.IO.DirectoryInfo '{padre}').GetAccessControl(); " +
            "foreach ($r in $a.Access) { if (([int]$r.PropagationFlags -band [int][System.Security.AccessControl.PropagationFlags]::InheritOnly) -ne 0) { " +
            "'PADRE_SOLO_HERENCIA=' + (Regla-AplicaAlObjeto $r.PropagationFlags) } }; " +
            $"$h = (New-Object System.IO.DirectoryInfo '{hijo}').GetAccessControl(); " +
            "foreach ($r in $h.Access) { $sid = $r.IdentityReference.Translate([System.Security.Principal.SecurityIdentifier]).Value; " +
            "if ($sid -eq 'S-1-1-0' -and $r.IsInherited) { 'HIJO_HEREDADA=' + (Regla-AplicaAlObjeto $r.PropagationFlags) } }");

        // En el padre, la regla «solo herencia» NO concede acceso al propio directorio…
        Assert.True(salida.Contains("PADRE_SOLO_HERENCIA=False"), "Salida de PowerShell:\n" + salida);
        // …pero el hijo recibe esa regla heredada (que el script revisa por separado).
        Assert.True(salida.Contains("HIJO_HEREDADA="), "Salida de PowerShell:\n" + salida);
    }
}
