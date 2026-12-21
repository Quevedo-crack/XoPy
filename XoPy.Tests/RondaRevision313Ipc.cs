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
        // Un proceso que NO es XoPy.exe crea la tubería antes de que XoPy la use y espera una petición.
        using var falso = new NamedPipeServerStream(Ipc.PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        var recibido = Task.Run(async () =>
        {
            await falso.WaitForConnectionAsync();
            using var lector = new StreamReader(falso, leaveOpen: true);
            return await lector.ReadLineAsync();
        });

        var request = new StartupRequest
        {
            Operation = OperationType.Copy,
            Paths = new List<string> { @"C:\secreto\archivo.txt" },
            Destination = @"D:\destino",
        };
        var resultado = await Task.Run(() => IpcClient.Send(request));

        // El cliente NO debe entregar la petición (rutas y destino) a un servidor que no es esta copia.
        // Primero la excepción capturada (si la hubo), como texto que el CI muestra en Expected/Actual.
        var ex = IpcClient.UltimaExcepcion;
        Assert.Equal("", ex is null ? "" : ex.GetType().FullName + " :: " + ex.Message);
        Assert.Equal(ResultadoEnvio.Fallido, resultado);
        var llego = await Task.WhenAny(recibido, Task.Delay(TimeSpan.FromSeconds(3))) == recibido;
        Assert.False(llego && await recibido is not null,
            "El servidor falso recibió la petición: el cliente no autenticó al servidor.");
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
