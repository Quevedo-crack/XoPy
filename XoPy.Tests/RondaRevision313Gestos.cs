using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>
/// AUDITORÍA 3.1.3, punto 10: el anti-eco se decide por la CLAVE DEL GESTO, no por una firma de 3 segundos.
/// Casos: pegados idénticos (gestos distintos), arrastres independientes, eco del mismo gesto (gancho y Explorador),
/// cancelar y reintentar, y una petición sin clave.
/// </summary>
public sealed class RondaRevision313Gestos
{
    [Fact]
    public void PegadosIdenticos_CadaGestoSeAtiende()
    {
        // Mismos archivos, mismo destino: dos Ctrl+V intencionados son dos gestos distintos.
        var puerta = new ExternalGestureGate();
        Assert.True(puerta.TryClaim("kbd:1"));
        Assert.True(puerta.TryClaim("kbd:2"));
    }

    [Fact]
    public void Eco_DelMismoGesto_SeDescarta()
    {
        // El gancho y el Explorador entregan el MISMO gesto: la segunda llegada es el eco.
        var puerta = new ExternalGestureGate();
        Assert.True(puerta.TryClaim("kbd:7"));
        Assert.False(puerta.TryClaim("kbd:7"));
        Assert.False(puerta.TryClaim("kbd:7"));
    }

    [Fact]
    public void ArrastresIndependientes_NoSeConfunden()
    {
        // Dos arrastres de los mismos archivos son dos gestos.
        var puerta = new ExternalGestureGate();
        Assert.True(puerta.TryClaim("drop:a1"));
        Assert.True(puerta.TryClaim("drop:b2"));
        Assert.False(puerta.TryClaim("drop:a1"));
    }

    [Fact]
    public void CancelarYReintentar_ElReintentoEsUnGestoNuevo()
    {
        // El usuario cancela el cuadro de listas; el reintento es otra pulsación con clave nueva y se atiende.
        var puerta = new ExternalGestureGate();
        Assert.True(puerta.TryClaim("kbd:10"));
        Assert.True(puerta.TryClaim("kbd:11"));
    }

    [Fact]
    public void SinClave_NoSeCorrelaciona()
    {
        var puerta = new ExternalGestureGate();
        Assert.True(puerta.TryClaim(null));
        Assert.True(puerta.TryClaim(null));
        Assert.True(puerta.TryClaim(string.Empty));
    }

    [Fact]
    public void Memoria_EstaAcotada_YLosMasRecientesSeRecuerdan()
    {
        var puerta = new ExternalGestureGate();
        for (var i = 0; i < ExternalGestureGate.Capacidad + 10; i++)
            Assert.True(puerta.TryClaim("kbd:" + i));

        // El más reciente sigue recordado (eco rechazado)…
        Assert.False(puerta.TryClaim("kbd:" + (ExternalGestureGate.Capacidad + 9)));
        // …y el más antiguo ya se olvidó (la lista no crece sin límite).
        Assert.True(puerta.TryClaim("kbd:0"));
    }
}
