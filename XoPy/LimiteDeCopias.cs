namespace XoPy;

/// <summary>
/// 3.2.5 (corrección pedida en la prueba): MaxActiveJobs limita DE VERDAD cuántas listas copian a la vez.
/// Antes solo lo miraba el arranque automático de la cola: «Copiar», «Copiar a la vez» y «Reanudar» podían
/// arrancar todas las que quisiera el usuario. Pura, para poder probarla sin la interfaz.
/// </summary>
public static class LimiteDeCopias
{
    public const int Minimo = 1;
    public const int Maximo = 32;

    /// <summary>Valor efectivo de Preferencias (nunca menos de 1 ni más de 32).</summary>
    public static int Efectivo(int configurado) => Math.Clamp(configurado, Minimo, Maximo);

    /// <summary>¿Puede arrancar una copia más? <paramref name="copiando"/> cuenta solo las que copian de verdad.</summary>
    public static bool HayHueco(int copiando, int configurado) => copiando < Efectivo(configurado);
}
