#if XOPY_AUTOPRUEBAS
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace XoPy;

/// <summary>
/// Prueba del arranque con Windows de la copia portable (<c>--self-test-arranque &lt;informe&gt;</c>), solo para CI.
/// ATENCIÓN: borra la entrada Run «XoPy» y su aprobación del usuario que la ejecuta. No la lances a mano en tu equipo.
/// Comprueba: la opción viene desactivada de fábrica; activarla escribe la entrada; desactivarla la borra
/// por completo (entrada, aprobación de «Inicio» y entradas obsoletas); una entrada ajena que existe se respeta;
/// y con una copia instalada en este equipo la portable no añade otra entrada.
/// </summary>
internal static class ArranqueSelfTest
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AprobadosKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Valor = "XoPy";

    public static int Run(string informe)
    {
        var lineas = new List<string>();
        var fallos = 0;
        void Check(string nombre, bool ok)
        {
            lineas.Add($"{nombre}={(ok ? "OK" : "FALLO")}");
            if (!ok) fallos++;
        }

        try
        {
            var exe = Application.ExecutablePath;
            var esperado = "\"" + exe + "\" --tray";
            const string ajena = "\"C:\\Windows\\System32\\notepad.exe\" --tray";

            Limpiar();
            Check("arranque_defecto_desactivado", !ShellIntegration.ArranqueSolicitado(new AppSettings()));

            if (ShellIntegration.HayCopiaInstalada())
            {
                // Con una copia instalada en el equipo, la portable NO añade su entrada, ni aunque la activen,
                // y quita la que hubiera dejado (aquí, una propia).
                lineas.Add("arranque_instalada_presente=si");
                PonerRun(esperado);
                ShellIntegration.SetAutoStart(true);
                Check("con_instalada_no_duplica", ValorRun() is null);
            }
            else
            {
                lineas.Add("arranque_instalada_presente=no");
                ShellIntegration.SetAutoStart(false);
                Check("sin_activar_sin_entrada", ValorRun() is null);

                // Windows tenía la entrada desactivada desde «Inicio»: al activarla en XoPy debe volver a arrancar.
                PonerAprobacion(desactivada: true);
                ShellIntegration.SetAutoStart(true);
                Check("activar_escribe_entrada", string.Equals(ValorRun(), esperado, StringComparison.OrdinalIgnoreCase));
                Check("activar_quita_desactivado_de_inicio", !ExisteAprobacion());

                ShellIntegration.SetAutoStart(false);
                Check("desactivar_quita_entrada", ValorRun() is null);
                Check("desactivar_quita_aprobacion", !ExisteAprobacion());

                // Una entrada obsoleta (apunta a un ejecutable que ya no existe) se quita al desactivar.
                PonerRun("\"C:\\XoPy-que-no-existe\\XoPy.exe\" --tray");
                ShellIntegration.SetAutoStart(false);
                Check("desactivar_quita_entrada_obsoleta", ValorRun() is null);

                // Una entrada ajena que sí existe no se toca.
                PonerRun(ajena);
                ShellIntegration.SetAutoStart(false);
                Check("desactivar_respeta_entrada_ajena", string.Equals(ValorRun(), ajena, StringComparison.OrdinalIgnoreCase));
            }

            Limpiar();
        }
        catch (Exception ex)
        {
            lineas.Add("excepcion=" + ex.Message.Replace('\r', ' ').Replace('\n', ' '));
            fallos++;
        }

        lineas.Add($"resultado={(fallos == 0 ? "OK" : "FALLO")}");
        try { File.WriteAllLines(informe, lineas); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return fallos == 0 ? 0 : 1;
    }

    private static string? ValorRun()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
        return run?.GetValue(Valor) as string;
    }

    private static void PonerRun(string valor)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        run?.SetValue(Valor, valor, RegistryValueKind.String);
    }

    private static void PonerAprobacion(bool desactivada)
    {
        using var aprobados = Registry.CurrentUser.CreateSubKey(AprobadosKey);
        // Primer byte: 0x02 = habilitada, 0x03 = deshabilitada por el usuario en «Inicio».
        aprobados?.SetValue(Valor, new byte[] { (byte)(desactivada ? 3 : 2), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
    }

    private static bool ExisteAprobacion()
    {
        using var aprobados = Registry.CurrentUser.OpenSubKey(AprobadosKey, writable: false);
        return aprobados?.GetValue(Valor) is not null;
    }

    private static void Limpiar()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            run?.DeleteValue(Valor, false);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        try
        {
            using var aprobados = Registry.CurrentUser.OpenSubKey(AprobadosKey, writable: true);
            aprobados?.DeleteValue(Valor, false);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }
}
#endif // XOPY_AUTOPRUEBAS
