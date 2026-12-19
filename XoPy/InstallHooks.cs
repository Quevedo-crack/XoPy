namespace XoPy;

/// <summary>
/// Argumentos que el instalador pasa a XoPy con «--install-hooks» para fijar, sin pasos manuales, las dos
/// opciones que el usuario marca en el asistente:
/// · «Usar XoPy al pegar con Ctrl+V» → copiador predeterminado (por defecto encendido).
/// · «Iniciar XoPy al encender el equipo» → arranque con Windows (por defecto encendido en la llamada,
///   pero el instalador añade --sin-arranque cuando la casilla está desmarcada).
/// Esta clase es pura (no toca el registro ni el disco) para poder probarla sin Windows.
/// </summary>
public static class InstallHooks
{
    public const string Comando = "--install-hooks";
    public const string SinArranque = "--sin-arranque";
    public const string SinCopiador = "--sin-copiador";

    /// <summary>¿Es una llamada del instalador para fijar el copiador y el arranque?</summary>
    public static bool Solicitado(IEnumerable<string> args) =>
        args.Any(arg => string.Equals(arg?.Trim(), Comando, StringComparison.OrdinalIgnoreCase));

    /// <summary>¿Ocupa la llamada solo banderas del instalador (sin abrir la ventana ni otra acción)?</summary>
    public static bool SoloBanderas(IEnumerable<string> args) =>
        args.All(arg => string.Equals(arg?.Trim(), Comando, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(arg?.Trim(), SinArranque, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(arg?.Trim(), SinCopiador, StringComparison.OrdinalIgnoreCase));

    /// <summary>Opciones que pide la llamada: copiador y arranque con Windows.</summary>
    public static (bool Copiador, bool Arranque) Opciones(IEnumerable<string> args)
    {
        var lista = args.ToList();
        var copiador = !lista.Any(arg => string.Equals(arg?.Trim(), SinCopiador, StringComparison.OrdinalIgnoreCase));
        var arranque = !lista.Any(arg => string.Equals(arg?.Trim(), SinArranque, StringComparison.OrdinalIgnoreCase));
        return (copiador, arranque);
    }
}
