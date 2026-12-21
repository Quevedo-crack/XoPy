using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading.Tasks;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 4: la tubería se autentica en ambos extremos y no se crea sin la marca de primera instancia.
/// Pruebas de integración con procesos FALSOS (esta prueba no es XoPy.exe) y con una tubería previa.
/// Colección serializada: todas usan el nombre real de la tubería.
/// </summary>
[Collection("tuberia-313")]
public sealed class RondaRevision313Ipc
{
    [Fact]
    public async Task Cliente_ServidorFalso_NoEnviaNada()
    {
        // El «servidor falso» debe ser OTRO PROCESO (no esta prueba): si fuera el mismo, su ruta coincidiría con la
        // del cliente y la comprobación de identidad lo aceptaría. Un PowerShell hijo crea la tubería, espera una
        // petición y anota si recibió algo.
        var carpeta = Path.Combine(Path.GetTempPath(), "xopy-r313-falso-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(carpeta);
        try
        {
            var script = Path.Combine(carpeta, "falso.ps1");
            var anotado = Path.Combine(carpeta, "recibido.txt");
            var listo = Path.Combine(carpeta, "listo.txt");
            File.WriteAllText(script, string.Join("\r\n", new[]
            {
                "$ErrorActionPreference = 'Stop'",
                $"$p = New-Object System.IO.Pipes.NamedPipeServerStream('{Ipc.PipeName}', 'InOut', 1, 'Byte', 'Asynchronous')",
                $"Set-Content -LiteralPath '{listo}' -Value 'LISTO'",
                "try {",
                "  $p.WaitForConnection()",
                "  $r = New-Object System.IO.StreamReader($p)",
                "  $linea = $r.ReadLine()",
                $"  if ($null -eq $linea) {{ Set-Content -LiteralPath '{anotado}' -Value 'NADA' }} else {{ Set-Content -LiteralPath '{anotado}' -Value ('RECIBIDO:' + $linea) }}",
                "} finally { $p.Dispose() }",
            }));

            using var falso = Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + script + "\"")
            { UseShellExecute = false, CreateNoWindow = true })!;

            // Esperar a que el proceso falso HAYA creado la tubería (lo anuncia con un archivo «listo»).
            var limite = DateTime.UtcNow.AddSeconds(30);
            while (!File.Exists(listo) && DateTime.UtcNow < limite)
                await Task.Delay(100);
            Assert.True(File.Exists(listo), "El proceso falso no creó la tubería a tiempo.");

            var request = new StartupRequest
            {
                Operation = OperationType.Copy,
                Paths = new List<string> { @"C:\secreto\archivo.txt" },
                Destination = @"D:\destino",
            };
            var resultado = await Task.Run(() => IpcClient.Send(request));

            // El cliente NO debe entregar la petición (rutas y destino) a un proceso que no es esta copia.
            // Si falla, el mensaje del CI muestra también la excepción capturada (Expected/Actual).
            var ex = IpcClient.UltimaExcepcion;
            Assert.Equal("Fallido", resultado + (ex is null ? "" : " | " + ex.GetType().Name + ": " + ex.Message));

            // El proceso falso cierra cuando el cliente se desconecta: debe haber anotado que NO recibió nada.
            falso.WaitForExit(20000);
            Assert.True(File.Exists(anotado), "El proceso falso no llegó a anotar nada.");
            Assert.Equal("NADA", File.ReadAllText(anotado).Trim());
        }
        finally
        {
            try { Directory.Delete(carpeta, true); } catch { }
        }
    }

    [Fact]
    public void TuberiaPrevia_NoSePuedeCrearLaPrimeraInstanciaOtraVez()
    {
        var nombre = "XoPy.Test.313." + Guid.NewGuid().ToString("N");
        // Otro proceso ya tiene la tubería: la primera instancia de XoPy no debe crearse encima.
        using var previa = new NamedPipeServerStream(nombre, PipeDirection.InOut, 1, PipeTransmissionMode.Byte);
        Assert.ThrowsAny<IOException>(() => IpcServer.CrearInstanciaPrimera(nombre));
    }

    [Fact]
    public void PrimeraInstancia_SeCreaYLiberaSinBloquearLaSiguiente()
    {
        var nombre = "XoPy.Test.313." + Guid.NewGuid().ToString("N");
        using (var primera = IpcServer.CrearInstanciaPrimera(nombre))
        {
            Assert.True(primera.IsAsync);
        }
        // Al cerrarse la primera instancia, el nombre vuelve a estar libre para la siguiente.
        using var segunda = IpcServer.CrearInstanciaPrimera(nombre);
        Assert.NotNull(segunda);
    }

    [Fact]
    public void Rechazo_SeInterpretaComoRechazadoYNoComoEntregado()
    {
        // El llamador corta el bucle de reintentos con Rechazado: la respuesta NO debe ser «Entregado».
        Assert.Equal(ResultadoEnvio.Rechazado, IpcClient.InterpretarRespuesta(Ipc.Rechazo));
        Assert.NotEqual(ResultadoEnvio.Entregado, IpcClient.InterpretarRespuesta(Ipc.Rechazo));
        Assert.Equal(ResultadoEnvio.Entregado, IpcClient.InterpretarRespuesta(Ipc.Ack));
    }
}
