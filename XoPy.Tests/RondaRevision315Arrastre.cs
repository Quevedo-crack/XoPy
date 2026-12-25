using System;
using System.Threading;
using System.Windows.Forms;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.1.5 (arrastre desde el Explorador a XoPy elevado): canal clásico WM_DROPFILES.
/// Son pruebas con ventanas reales de Windows (no de texto): crean un formulario, le piden aceptar archivos
/// y comprueban el estado real del handle y el filtro de mensajes.
/// La prueba física (Explorador → XoPy elevado) sigue siendo manual.
/// </summary>
public sealed class RondaRevision315Arrastre
{
    /// <summary>Ejecuta la acción en un hilo STA (WinForms lo necesita) y repropaga cualquier excepción.</summary>
    private static void EnStaThread(Action accion)
    {
        Exception? error = null;
        var hilo = new Thread(() =>
        {
            try { accion(); }
            catch (Exception ex) { error = ex; }
        });
        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
        hilo.Join();
        if (error is not null) throw new InvalidOperationException("La prueba de ventana falló", error);
    }

    [Fact]
    public void PermitirMensajesEnProceso_NoLanza()
    {
        // Registra el resultado de ChangeWindowMessageFilter para cada mensaje; no debe lanzar nunca.
        ArrastreClasico.PermitirMensajesEnProceso();
        Assert.Equal(0x0233, ArrastreClasico.WM_DROPFILES);
    }

    [Fact]
    public void Aceptar_DejaLaVentanaAceptandoArchivos() => EnStaThread(() =>
    {
        using var formulario = new Form();
        var handle = formulario.Handle;
        Assert.NotEqual(IntPtr.Zero, handle);

        ArrastreClasico.Aceptar(handle);

        Assert.True(ArrastreClasico.Acepta(handle), "la ventana debe aceptar archivos por el canal clásico");
    });

    [Fact]
    public void Filtro_CapturaWmDropfilesDeUnaVentanaNuestra() => EnStaThread(() =>
    {
        using var formulario = new Form();
        var handle = formulario.Handle;
        var recibidos = 0;
        var filtro = new ArrastreClasico.Filtro(h => ArrastreClasico.EsDeEsta(handle, h), _ => recibidos++);

        var mensaje = Message.Create(handle, ArrastreClasico.WM_DROPFILES, IntPtr.Zero, IntPtr.Zero);
        var consumido = filtro.PreFilterMessage(ref mensaje);

        Assert.True(consumido);
        Assert.Equal(1, recibidos);
    });

    [Fact]
    public void Filtro_NoCapturaOtrosMensajesNiVentanasAjenas() => EnStaThread(() =>
    {
        using var formulario = new Form();
        var handle = formulario.Handle;
        var recibidos = 0;
        var filtro = new ArrastreClasico.Filtro(h => ArrastreClasico.EsDeEsta(handle, h), _ => recibidos++);

        var otroMensaje = Message.Create(handle, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        Assert.False(filtro.PreFilterMessage(ref otroMensaje));

        var ajeno = Message.Create(IntPtr.Zero, ArrastreClasico.WM_DROPFILES, IntPtr.Zero, IntPtr.Zero);
        Assert.False(filtro.PreFilterMessage(ref ajeno));

        Assert.Equal(0, recibidos);
    });
}
