namespace XoPy;

/// <summary>
/// Cuentas de la cola (En cola, Sin copiar, Finalizados, En curso, En pausa) en UNA sola pasada y sin
/// interfaz. Cada archivo cae en EXACTAMENTE una de las tres pestañas; «En curso» y «En pausa» son
/// subconjuntos de «En cola», así que nunca se suman dos veces.
/// </summary>
public readonly record struct CuentasDeCola(
    int Total,
    int EnCola,
    int SinCopiar,
    int ConError,
    int Finalizados,
    int EnCurso,
    int EnPausa)
{
    /// <summary>Invariante: las tres pestañas suman exactamente el total de archivos.</summary>
    public bool Cuadra => EnCola + SinCopiar + Finalizados == Total;
}

public static class ContadoresDeCola
{
    /// <summary>Pestaña a la que pertenece un estado. Es la única regla de reparto (la usa la interfaz).</summary>
    public static CuentaPestana PestanaDe(ItemState estado) => estado switch
    {
        ItemState.Completed => CuentaPestana.Finalizado,
        ItemState.Failed or ItemState.Cancelled or ItemState.Skipped => CuentaPestana.SinCopiar,
        _ => CuentaPestana.EnCola,
    };

    public enum CuentaPestana { EnCola, SinCopiar, Finalizado }

    /// <summary>Recuenta la lista entera en una pasada. Las carpetas no cuentan: solo archivos.</summary>
    public static CuentasDeCola Calcular(IEnumerable<TransferItem> items)
    {
        var total = 0;
        var enCola = 0;
        var sinCopiar = 0;
        var conError = 0;
        var finalizados = 0;
        var enCurso = 0;
        var enPausa = 0;
        foreach (var item in items)
        {
            if (item.Kind == ItemKind.Folder) continue;
            total++;
            switch (PestanaDe(item.State))
            {
                case CuentaPestana.Finalizado: finalizados++; break;
                case CuentaPestana.SinCopiar:
                    sinCopiar++;
                    if (item.State == ItemState.Failed) conError++;
                    break;
                default:
                    enCola++;
                    if (item.State is ItemState.Running or ItemState.Verifying) enCurso++;
                    else if (item.State == ItemState.Paused) enPausa++;
                    break;
            }
        }
        return new CuentasDeCola(total, enCola, sinCopiar, conError, finalizados, enCurso, enPausa);
    }
}
