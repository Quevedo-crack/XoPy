using System;

namespace XoPy;

/// <summary>
/// UN SOLO FORMATO para el texto de la bandeja (el que sale al pasar el ratón por el icono).
/// 3.1.7: antes había tres generadores distintos («copia 1: 0 % (en pausa)», «copia 2: 1 % · en pausa»
/// y «XoPy — 45 % · en pausa»). Ahora todos pasan por aquí:
///   XoPy — copia N: P %            (copiando)
///   XoPy — copia N: P % · en pausa (en pausa)
/// El separador es siempre «·» y la pausa siempre va al final, con el mismo texto.
/// </summary>
public static class TextosBandeja
{
    /// <summary>Límite de Windows para el texto del icono de la bandeja (63 caracteres con el cero final).</summary>
    public const int LimiteTexto = 62;

    public static string Copia(int numero, int porcentaje, bool enPausa)
    {
        var texto = $"XoPy — copia {Math.Max(1, numero)}: {Math.Clamp(porcentaje, 0, 100)} %";
        if (enPausa) texto += " · en pausa";
        return Recortar(texto);
    }

    /// <summary>Recorta el texto a lo que admite el icono, con «…» al final cuando hace falta.</summary>
    public static string Recortar(string texto)
        => texto.Length > LimiteTexto ? texto[..(LimiteTexto - 3)] + "…" : texto;
}
