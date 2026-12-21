using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 14: pruebas REALES de «enviar a la Papelera» en Windows. Cubren archivo, carpeta,
/// archivo bloqueado, acceso denegado, ruta relativa, ruta inexistente y el borrado PERMANENTE de respaldo (sin
/// Papelera). Se ejecutan en el CI de Windows.
/// <para>
/// NO cubiertas aquí (necesitan una prueba manual en Windows): «sin Papelera» en la unidad (se cambiaría la
/// configuración del sistema) y «operación abortada por el usuario» (requiere un cuadro de Windows que responder).
/// </para>
/// </summary>
public sealed class RondaRevision313Papelera : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "xopy-r313-papelera-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<Action> _restaurar = new();

    public RondaRevision313Papelera() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        // Primero se deshacen los DENY, para que la limpieza pueda borrar.
        for (var i = _restaurar.Count - 1; i >= 0; i--)
        {
            try { _restaurar[i](); } catch { }
        }
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void Archivo_SeEnviaALaPapelera_YDesaparece()
    {
        var ruta = Path.Combine(_root, "archivo.txt");
        File.WriteAllText(ruta, "contenido");

        Assert.True(ShellFile.Recycle(ruta));
        Assert.False(File.Exists(ruta), "El archivo debe haber salido de su origen.");
    }

    [Fact]
    public void Carpeta_ConContenido_SeEnviaALaPapelera()
    {
        var carpeta = Path.Combine(_root, "carpeta");
        Directory.CreateDirectory(Path.Combine(carpeta, "sub"));
        File.WriteAllText(Path.Combine(carpeta, "sub", "hijo.txt"), "dentro");

        Assert.True(ShellFile.Recycle(carpeta));
        Assert.False(Directory.Exists(carpeta), "La carpeta debe haber salido de su origen.");
    }

    [Fact]
    public void ArchivoBloqueado_NoSeDaPorEnviado_YSigueEnSuOrigen()
    {
        var ruta = Path.Combine(_root, "bloqueado.txt");
        File.WriteAllText(ruta, "en uso");
        using var abierto = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.False(ShellFile.Recycle(ruta));
        Assert.True(File.Exists(ruta), "Un archivo bloqueado no puede darse por enviado a la Papelera.");
    }

    [Fact]
    public void AccesoDenegado_NoSeDaPorEnviado_YSigueEnSuOrigen()
    {
        var carpeta = Path.Combine(_root, "denegada");
        Directory.CreateDirectory(carpeta);
        var ruta = Path.Combine(carpeta, "protegido.txt");
        File.WriteAllText(ruta, "protegido");

        var sid = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("Sin SID del usuario actual.");
        DenegarBorrado(new FileInfo(ruta), sid, FileSystemRights.Delete);
        DenegarBorrado(new DirectoryInfo(carpeta), sid, FileSystemRights.DeleteSubdirectoriesAndFiles);

        Assert.False(ShellFile.Recycle(ruta));
        Assert.True(File.Exists(ruta), "Con el borrado denegado el archivo no puede desaparecer de su origen.");
    }

    [Fact]
    public void RutaRelativa_SeResuelveAntesDeEnviar()
    {
        var ruta = Path.Combine(_root, "relativo.txt");
        File.WriteAllText(ruta, "relativo");
        var relativa = Path.GetRelativePath(Environment.CurrentDirectory, ruta);

        Assert.True(ShellFile.Recycle(relativa));
        Assert.False(File.Exists(ruta));
    }

    [Fact]
    public void RutaInexistente_DevuelveFalso_SinLanzar()
    {
        var ruta = Path.Combine(_root, "no-existe.txt");
        Assert.False(ShellFile.Recycle(ruta));
    }

    [Fact]
    public async System.Threading.Tasks.Task BorradoPermanenteDeRespaldo_NoPasaPorLaPapelera()
    {
        // Con «Enviar a la Papelera» desactivado, el elemento se borra del disco (no se mueve a la Papelera).
        var ruta = Path.Combine(_root, "permanente.txt");
        File.WriteAllText(ruta, "se borra de verdad");

        var item = new TransferItem
        {
            Kind = ItemKind.File,
            Operation = OperationType.Delete,
            SourcePath = ruta,
            RelativePath = Path.GetFileName(ruta),
            SizeBytes = 0,
            State = ItemState.Pending,
        };
        var options = new EngineOptions
        {
            Destination = Path.GetTempPath(),
            Conflict = ConflictPolicy.Overwrite,
            OnError = ErrorPolicy.Skip,
            Parallelism = 1,
            PreserveTimestamps = false,
            Engine = CopyEngineKind.Managed,
            UseRecycleBin = false,
            SecureDeletePasses = 0,
        };
        var engine = new CopyEngine();
        Assert.True(engine.Start(new[] { item }, options));
        var limite = DateTime.UtcNow.AddSeconds(60);
        while (engine.IsRunning && DateTime.UtcNow < limite) await System.Threading.Tasks.Task.Delay(20);

        Assert.False(File.Exists(ruta));
        Assert.Equal(ItemState.Completed, item.State);
    }

    private void DenegarBorrado(FileSystemInfo objeto, SecurityIdentifier sid, FileSystemRights derechos)
    {
        var regla = new FileSystemAccessRule(sid, derechos, AccessControlType.Deny);
        if (objeto is DirectoryInfo dir)
        {
            var acl = dir.GetAccessControl();
            acl.AddAccessRule(regla);
            dir.SetAccessControl(acl);
            _restaurar.Add(() =>
            {
                var d = new DirectoryInfo(dir.FullName);
                var deshecha = d.GetAccessControl();
                deshecha.RemoveAccessRule(regla);
                d.SetAccessControl(deshecha);
            });
        }
        else
        {
            var fichero = (FileInfo)objeto;
            var acl = fichero.GetAccessControl();
            acl.AddAccessRule(regla);
            fichero.SetAccessControl(acl);
            _restaurar.Add(() =>
            {
                var f = new FileInfo(fichero.FullName);
                var deshecha = f.GetAccessControl();
                deshecha.RemoveAccessRule(regla);
                f.SetAccessControl(deshecha);
            });
        }
    }
}
