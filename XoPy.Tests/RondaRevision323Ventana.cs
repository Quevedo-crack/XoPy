using XoPy;
using System.Drawing;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// 3.2.3: la vista completa recupera su tamaño al volver desde la banda (captura 167: mal ajustada tras
/// cambiar el tamaño de la banda). Se prueba la decisión pura; la geometría real va en Windows.
/// </summary>
public sealed class RondaRevision323Ventana
{
    [Fact]
    public void SinCambiarLaBanda_VuelveElAnchoGuardado()
    {
        var r = GeometriaVentana.VistaCompletaAlVolver(
            anchoActual: 923, altoActual: 300, anchoAlEntrar: 923,
            anchoGuardado: 1200, altoGuardado: 838, minimoAncho: 820, minimoAlto: 560);
        Assert.Equal(new Size(1200, 838), r);
    }

    [Fact]
    public void BandaCambiadaPorElUsuario_RespetaElAnchoQueDejo()
    {
        var r = GeometriaVentana.VistaCompletaAlVolver(
            anchoActual: 1000, altoActual: 300, anchoAlEntrar: 923,
            anchoGuardado: 1200, altoGuardado: 838, minimoAncho: 820, minimoAlto: 560);
        Assert.Equal(1000, r.Width);
        Assert.Equal(838, r.Height);
    }

    [Fact]
    public void AnchoDesconocido_VuelveElGuardado()
    {
        var r = GeometriaVentana.VistaCompletaAlVolver(923, 300, 0, 1200, 838, 820, 560);
        Assert.Equal(1200, r.Width);
    }

    [Fact]
    public void SinGuardado_AltoNuncaBajaDe560YAnchoNoBajaDelMinimo()
    {
        var r = GeometriaVentana.VistaCompletaAlVolver(600, 200, 600, 0, 0, 820, 560);
        Assert.Equal(820, r.Width);
        Assert.Equal(560, r.Height);
    }
}
