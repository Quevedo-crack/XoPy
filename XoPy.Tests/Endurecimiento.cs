using System.ComponentModel;
using System.IO;
using System.Security.AccessControl;
using System.Threading.Tasks;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>Auditoría complementaria: códigos Win32, errores permanentes, tubería acotada y opciones por defecto.</summary>
public class Endurecimiento
{
    [Fact]
    public void CodigoWin32_SoloSeExtraeDeHresultFacilidad7()
    {
        Assert.Equal(32, CopyEngine.Win32CodeOf(new IOException("en uso", unchecked((int)0x80070020))));
        // Un HRESULT de otra familia NO es un código Win32: no se interpreta.
        Assert.Equal(0, CopyEngine.Win32CodeOf(new IOException("otro", unchecked((int)0x80004005))));
        Assert.Equal(0, CopyEngine.Win32CodeOf(new IOException("otro", 0x0002)));
    }

    [Fact]
    public void CodigoWin32_DeWin32ExceptionUsaElCodigoNativo()
    {
        Assert.Equal(5, CopyEngine.Win32CodeOf(new Win32Exception(5)));
    }

    [Fact]
    public void ErroresPermanentes_NoSeReintentan()
    {
        Assert.True(CopyEngine.EsErrorPermanente(new FileNotFoundException("no")));
        Assert.True(CopyEngine.EsErrorPermanente(new DirectoryNotFoundException("no")));
        Assert.True(CopyEngine.EsErrorPermanente(new PathTooLongException("largo")));
        // Acceso denegado y «en uso» sí son transitorios (antivirus, otro programa): se reintentan.
        Assert.False(CopyEngine.EsErrorPermanente(new IOException("acceso", unchecked((int)0x80070005))));
        Assert.False(CopyEngine.EsErrorPermanente(new IOException("en uso", unchecked((int)0x80070020))));
    }

    [Fact]
    public void BorradoSeguro_CarpetaIlegibleSeReportaNoSeOculta()
    {
        // AUDITORÍA 3.1.3: la versión anterior usaba una ruta INEXISTENTE y no probaba nada.
        // Ahora: carpeta REAL con una ACL que deniega listarla y leerla. Si la ACL no aplica en el entorno,
        // la prueba falla (no pasa en falso).
        var carpeta = Path.Combine(Path.GetTempPath(), "xopy-ilegible-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(carpeta);
        var archivo = Path.Combine(carpeta, "dentro.txt");
        File.WriteAllText(archivo, "CONTENIDO PROTEGIDO");
        var todos = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null);
        try
        {
            var acl = new DirectoryInfo(carpeta).GetAccessControl();
            acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(todos,
                System.Security.AccessControl.FileSystemRights.ListDirectory | System.Security.AccessControl.FileSystemRights.ReadData,
                System.Security.AccessControl.AccessControlType.Deny));
            new DirectoryInfo(carpeta).SetAccessControl(acl);

            var legible = true;
            try { Directory.GetFiles(carpeta); } catch { legible = false; }
            Assert.False(legible, "La ACL no bloquea la lectura en este entorno: la prueba no es válida.");

            var avisos = new List<string>();
            Assert.Empty(CopyEngine.EnumerateFiles(carpeta, avisos.Add).ToList());
            Assert.Contains(carpeta, avisos);
            Assert.True(File.Exists(archivo), "El archivo protegido no debe borrarse.");
        }
        finally
        {
            try
            {
                var acl = new DirectoryInfo(carpeta).GetAccessControl();
                acl.RemoveAccessRule(new System.Security.AccessControl.FileSystemAccessRule(todos,
                    System.Security.AccessControl.FileSystemRights.ListDirectory | System.Security.AccessControl.FileSystemRights.ReadData,
                    System.Security.AccessControl.AccessControlType.Deny));
                new DirectoryInfo(carpeta).SetAccessControl(acl);
            }
            catch { }
            try { Directory.Delete(carpeta, true); } catch { }
        }
    }

    [Fact]
    public void DestinoDeLista_LoYaAnadidoConservaSuCarpetaAlCambiarla()
    {
        // Cambiar el destino de una lista parada solo debe valer para lo NUEVO. Lo que ya estaba
        // (sin carpeta propia) se fija a su destino anterior; lo que tenía carpeta propia la conserva.
        var viejo = new TransferItem
        {
            Kind = ItemKind.File, Operation = OperationType.Copy,
            SourcePath = @"C:\origen\a.bin", RelativePath = "a.bin", State = ItemState.Pending,
        };
        var propio = new TransferItem
        {
            Kind = ItemKind.File, Operation = OperationType.Copy,
            SourcePath = @"C:\origen\b.bin", RelativePath = "b.bin", State = ItemState.Pending,
            DestinationRoot = @"D:\propia",
        };
        var terminado = new TransferItem
        {
            Kind = ItemKind.File, Operation = OperationType.Copy,
            SourcePath = @"C:\origen\c.bin", RelativePath = "c.bin", State = ItemState.Completed,
        };
        MainForm.PinUnpinnedItems(new[] { viejo, propio, terminado }, @"E:\anterior");
        Assert.Equal(@"E:\anterior", viejo.DestinationRoot);
        Assert.Equal(@"D:\propia", propio.DestinationRoot);
        Assert.Null(terminado.DestinationRoot);
    }

    [Fact]
    public void Historial_TalComoQuedoConservaCadaElementoYSuDestino()
    {
        // Dos carpetas «Fotos» de orígenes distintos con destinos distintos, un archivo copiado a dos destinos y
        // todos los estados. Antes se volvían a añadir desde el disco y se fundían por nombre.
        var fotosA = new TransferItem { Kind = ItemKind.Folder, SourcePath = @"D:\a\Fotos", RelativePath = "Fotos", DestinationPath = @"X:\Fotos", DestinationRoot = @"X:\", Operation = OperationType.Copy, State = ItemState.Pending };
        var fotosB = new TransferItem { Kind = ItemKind.Folder, SourcePath = @"E:\b\Fotos", RelativePath = "Fotos", DestinationPath = @"Y:\Fotos", DestinationRoot = @"Y:\", Operation = OperationType.Copy, State = ItemState.Pending };
        var hecho = new TransferItem { Kind = ItemKind.File, ParentId = fotosA.Id, Depth = 1, SourcePath = @"D:\a\Fotos\1.jpg", RelativePath = @"Fotos\1.jpg", SizeBytes = 10, Operation = OperationType.Copy, State = ItemState.Completed };
        var cancelado = new TransferItem { Kind = ItemKind.File, ParentId = fotosA.Id, Depth = 1, SourcePath = @"D:\a\Fotos\2.jpg", RelativePath = @"Fotos\2.jpg", SizeBytes = 20, Operation = OperationType.Copy, State = ItemState.Cancelled };
        var saltado = new TransferItem { Kind = ItemKind.File, ParentId = fotosB.Id, Depth = 1, SourcePath = @"E:\b\Fotos\1.jpg", RelativePath = @"Fotos\1.jpg", SizeBytes = 30, Operation = OperationType.Copy, State = ItemState.Skipped };
        var enCurso = new TransferItem { Kind = ItemKind.File, ParentId = fotosB.Id, Depth = 1, SourcePath = @"E:\b\Fotos\3.jpg", RelativePath = @"Fotos\3.jpg", SizeBytes = 40, Operation = OperationType.Copy, State = ItemState.Running };
        var doc1 = new TransferItem { Kind = ItemKind.File, SourcePath = @"C:\s\doc.txt", DestinationRoot = @"X:\", SizeBytes = 5, Operation = OperationType.Move, RequestedOperation = OperationType.Move, State = ItemState.Failed, Error = "Sin permiso" };
        var doc2 = new TransferItem { Kind = ItemKind.File, SourcePath = @"C:\s\doc.txt", DestinationRoot = @"Y:\", SizeBytes = 5, Operation = OperationType.Copy, State = ItemState.Pending };
        var original = new List<TransferItem> { fotosA, hecho, cancelado, fotosB, saltado, enCurso, doc1, doc2 };

        // Mismo camino que el historial: a JSON y de vuelta.
        var json = System.Text.Json.JsonSerializer.Serialize(new HistoryEntry { Items = original.Select(HistoryRestore.ToHistoryItem).ToList() });
        var entrada = System.Text.Json.JsonSerializer.Deserialize<HistoryEntry>(json)!;
        var restaurada = new List<TransferItem>();
        // Esta prueba mide la FIDELIDAD DEL ESTADO (rutas de ejemplo que no existen): el origen se da por existente.
        // La regla «pendiente sin origen = no disponible» tiene sus pruebas en RondaRevision313Historial.
        HistoryRestore.RestoreItemsExactly(restaurada, entrada.Items, _ => true);

        // Mismo número de elementos, y las dos carpetas «Fotos» siguen separadas.
        Assert.Equal(original.Count, restaurada.Count);
        var carpetas = restaurada.Where(x => x.Kind == ItemKind.Folder && x.Name == "Fotos").ToList();
        Assert.Equal(2, carpetas.Count);
        Assert.Equal(2, carpetas.Select(x => x.DestinationPath).Distinct().Count());
        // Cada archivo sigue dentro de SU carpeta.
        var nuevaA = carpetas.Single(x => x.DestinationPath == @"X:\Fotos");
        var nuevaB = carpetas.Single(x => x.DestinationPath == @"Y:\Fotos");
        Assert.Equal(2, restaurada.Count(x => x.ParentId == nuevaA.Id));
        Assert.Equal(2, restaurada.Count(x => x.ParentId == nuevaB.Id));
        // Cada estado vuelve igual; lo que estaba copiándose vuelve como pendiente.
        Assert.Equal(ItemState.Completed, restaurada.Single(x => x.SourcePath == @"D:\a\Fotos\1.jpg").State);
        Assert.Equal(ItemState.Cancelled, restaurada.Single(x => x.SourcePath == @"D:\a\Fotos\2.jpg").State);
        Assert.Equal(ItemState.Skipped, restaurada.Single(x => x.SourcePath == @"E:\b\Fotos\1.jpg").State);
        Assert.Equal(ItemState.Pending, restaurada.Single(x => x.SourcePath == @"E:\b\Fotos\3.jpg").State);
        // El mismo archivo a dos destinos sigue siendo dos elementos, cada uno con su destino y su error.
        var copias = restaurada.Where(x => x.SourcePath == @"C:\s\doc.txt").ToList();
        Assert.Equal(2, copias.Count);
        Assert.Equal(2, copias.Select(x => x.DestinationRoot).Distinct().Count());
        Assert.Equal(ItemState.Failed, copias.Single(x => x.DestinationRoot == @"X:\").State);
        Assert.Equal("Sin permiso", copias.Single(x => x.DestinationRoot == @"X:\").Error);
        Assert.Equal(OperationType.Move, copias.Single(x => x.DestinationRoot == @"X:\").Operation);
    }

    [Fact]
    public void Multihilo_AutomaticoRecomiendaYManualManda()
    {
        // Automático (3.1.9): el número que decide el copiador, sin tope ni mínimo de Preferencias.
        Assert.Equal(1, CopyEngine.ThreadsFor(auto: true, on: false, tope: 4, recomendado: 1));
        Assert.Equal(4, CopyEngine.ThreadsFor(auto: true, on: false, tope: 4, recomendado: 4));
        Assert.Equal(2, CopyEngine.ThreadsFor(auto: true, on: false, tope: 4, recomendado: 2));
        Assert.Equal(7, CopyEngine.ThreadsFor(auto: true, on: false, tope: 4, recomendado: 7));
        // Manual encendido: SIEMPRE el número de Preferencias, nunca uno que decida el motor.
        Assert.Equal(4, CopyEngine.ThreadsFor(auto: false, on: true, tope: 4, recomendado: 1));
        Assert.Equal(3, CopyEngine.ThreadsFor(auto: false, on: true, tope: 3, recomendado: 4));
        // Manual «no»: uno aunque la recomendación diga varios.
        Assert.Equal(1, CopyEngine.ThreadsFor(auto: false, on: false, tope: 4, recomendado: 4));
    }

    [Fact]
    public async Task Tuberia_LeeUnaLineaCompleta()
    {
        using var reader = new StringReader("{\"a\":1}\r\nresto");
        var linea = await IpcServer.LeerLineaAcotada(reader, 1024);
        Assert.Equal("{\"a\":1}", linea);
    }

    [Fact]
    public async Task Tuberia_MensajeIncompletoDevuelveNull()
    {
        using var reader = new StringReader("sin salto de linea");
        Assert.Null(await IpcServer.LeerLineaAcotada(reader, 1024));
    }

    [Fact]
    public async Task Tuberia_PeticionDemasiadoLargaSeRechaza()
    {
        using var reader = new StringReader(new string('x', 200) + "\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => IpcServer.LeerLineaAcotada(reader, 100));
    }

    [Fact]
    public void Limite_SinLimiteNoEspera()
    {
        var engine = new CopyEngine();
        Assert.Equal(0, engine.ThrottleDelayMs(1024 * 1024, 0));
        Assert.Equal(0, engine.ThrottleDelayMs(0, 1024));
    }

    [Fact]
    public void Reemplazo_LaAutorizacionNoViene_PorDefecto()
    {
        Assert.False(new EngineOptions().ReplaceSpaceAuthorized);
    }

    [Fact]
    public void Historial_DevolverConservaCanceladosYSaltados()
    {
        // C-06: lo cancelado o saltado al parar debe volver con su estado «Sin copiar»,
        // no como pendiente. Lo ya terminado nunca cambia.
        var cancelado = new TransferItem { Kind = ItemKind.File, SourcePath = @"C:\o\a.bin", State = ItemState.Pending };
        var saltado = new TransferItem { Kind = ItemKind.File, SourcePath = @"C:\o\b.bin", State = ItemState.Pending };
        var terminado = new TransferItem { Kind = ItemKind.File, SourcePath = @"C:\o\c.bin", State = ItemState.Completed };
        var items = new[] { cancelado, saltado, terminado };
        MainForm.ApplyRestoredState(items, new[] { @"C:\o\a.bin" }, ItemState.Cancelled, "x");
        MainForm.ApplyRestoredState(items, new[] { @"C:\o\b.bin", @"C:\o\c.bin" }, ItemState.Skipped, "y");
        Assert.Equal(ItemState.Cancelled, cancelado.State);
        Assert.Equal(ItemState.Skipped, saltado.State);
        Assert.Equal(ItemState.Completed, terminado.State);
    }

    [Fact]
    public void Tuberia_AckSoloConAceptacionReal()
    {
        // C-08: un fallo del manejador NO se responde como OK; un reintento de una petición en curso no es éxito falso.
        Assert.Equal(Ipc.Ack, IpcServer.RespuestaPara(IpcServer.EstadoPeticion.Hecho));
        Assert.Equal(Ipc.Error, IpcServer.RespuestaPara(IpcServer.EstadoPeticion.Error));
        Assert.Equal(Ipc.EnCurso, IpcServer.RespuestaPara(IpcServer.EstadoPeticion.EnCurso));
        Assert.Equal(ResultadoEnvio.Entregado, IpcClient.InterpretarRespuesta(Ipc.Ack));
        Assert.Equal(ResultadoEnvio.Entregado, IpcClient.InterpretarRespuesta(Ipc.EnCurso));
        Assert.Equal(ResultadoEnvio.Fallido, IpcClient.InterpretarRespuesta(Ipc.Error));
        Assert.Equal(ResultadoEnvio.SinRespuesta, IpcClient.InterpretarRespuesta(null));
    }

    [Fact]
    public void Columnas_ReducidaNoEmpujaLaVentana()
    {
        // C-05: una columna crece hasta su contenido SOLO con el hueco de la ventana. Lo que no cabe se corta
        // con «…»; antes crecía entera, empujaba las demás fuera de la ventana y la vista compacta se descuadraba.
        Assert.Equal(100, MainForm.AnchoDeColumna(100, 80, 0));    // ya cabe: no encoge
        Assert.Equal(300, MainForm.AnchoDeColumna(100, 300, 500)); // hay hueco de sobra: crece entera
        Assert.Equal(150, MainForm.AnchoDeColumna(100, 300, 50));  // solo hay 50 px de hueco: crece 50
        Assert.Equal(100, MainForm.AnchoDeColumna(100, 300, -20)); // sin hueco: no crece
    }

    [Fact]
    public void CopiaPortable_NoSeTomaPorInstalada()
    {
        // Tras desinstalar, la copia PORTABLE no debe volver a registrar «Enviar a» ni el resto de la integración
        // con el Explorador: solo la copia instalada (dentro de Archivos de programa) lo hace.
        Assert.True(ShellIntegration.EsRutaInstalada(@"C:\Program Files\XoPy\XoPy.exe", @"C:\Program Files", @"C:\Program Files (x86)"));
        Assert.False(ShellIntegration.EsRutaInstalada(@"D:\Portable\XoPy.exe", @"C:\Program Files", @"C:\Program Files (x86)"));
        Assert.False(ShellIntegration.EsRutaInstalada(@"C:\Program Files Extra\XoPy.exe", @"C:\Program Files"));
    }

    [Fact]
    public void Mover_MismoDisco_EsRenombradoYNoNecesitaEspacio()
    {
        // Mover dentro del mismo volumen se hace con el renombrado de Windows (instantáneo), así que no
        // debe pedir espacio libre. Copiar, mover a otro volumen o con destinos adicionales sí cuenta.
        var carpeta = Path.Combine(Path.GetTempPath(), "xopy-mismo-disco");
        var mismo = new TransferItem { Kind = ItemKind.File, Operation = OperationType.Move, SourcePath = Path.Combine(carpeta, "a.bin"), SizeBytes = 500 };
        var copia = new TransferItem { Kind = ItemKind.File, Operation = OperationType.Copy, RequestedOperation = OperationType.Copy, SourcePath = Path.Combine(carpeta, "c.bin"), SizeBytes = 200 };
        var otroVolumen = new TransferItem { Kind = ItemKind.File, Operation = OperationType.Move, SourcePath = Path.Combine(carpeta, "b.bin"), SizeBytes = 300, DestinationRoot = @"Z:\destino" };
        Assert.True(CopyEngine.SeRenombraEnMismoVolumen(mismo, OperationType.Move, carpeta, true));
        Assert.False(CopyEngine.SeRenombraEnMismoVolumen(copia, OperationType.Move, carpeta, true));
        Assert.False(CopyEngine.SeRenombraEnMismoVolumen(mismo, OperationType.Move, carpeta, false));
        Assert.False(CopyEngine.SeRenombraEnMismoVolumen(otroVolumen, OperationType.Move, carpeta, true));
    }

    [Fact]
    public void SinCopiar_VolverALaColaDevuelveSoloLoNoCopiado()
    {
        // «Volver a la cola» de «Sin copiar»: cancelados, saltados y con error vuelven a Pendiente;
        // lo copiado no se toca y las carpetas no cuentan.
        var items = new List<TransferItem>
        {
            new() { Kind = ItemKind.File, SourcePath = @"C:\o\a.bin", State = ItemState.Cancelled, Error = "x" },
            new() { Kind = ItemKind.File, SourcePath = @"C:\o\b.bin", State = ItemState.Skipped, Error = "y" },
            new() { Kind = ItemKind.File, SourcePath = @"C:\o\c.bin", State = ItemState.Failed, Error = "z" },
            new() { Kind = ItemKind.File, SourcePath = @"C:\o\d.bin", State = ItemState.Completed },
            new() { Kind = ItemKind.Folder, SourcePath = @"C:\o", State = ItemState.Failed },
        };
        var devueltos = MainForm.ReopenUncopied(items);
        Assert.Equal(3, devueltos.Count);
        Assert.All(items.Take(3), item => Assert.Equal(ItemState.Pending, item.State));
        Assert.All(items.Take(3), item => Assert.Null(item.Error));
        Assert.Equal(ItemState.Completed, items[3].State);
        Assert.Equal(ItemState.Failed, items[4].State);
    }
}
