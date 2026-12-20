using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>P1 (1): el permiso UIPI del arrastre cubre el canal OLE y los mensajes de archivos.</summary>
public class RondaRevision312Arrastre
{
    [Fact]
    public void Arrastre_PermisoUipiCubreMensajesDeArchivosYOle()
    {
        Assert.Equal("OleMainThreadWndClass", ArrastreUipi.ClaseVentanaOle);
        Assert.Contains((uint)0x0233, ArrastreUipi.Mensajes); // WM_DROPFILES
        Assert.Contains((uint)0x004A, ArrastreUipi.Mensajes); // WM_COPYDATA
        Assert.Contains((uint)0x0049, ArrastreUipi.Mensajes); // WM_COPYGLOBALDATA
    }

    [Fact]
    public void Arrastre_PermitirEnHiloActualNuncaLanza()
    {
        // En CI no hay ventana OLE de la interfaz: debe ser un no-op seguro, no una excepción.
        ArrastreUipi.PermitirEnHiloActual();
        Assert.IsType<bool>(ArrastreUipi.EsElevada());
    }
}
