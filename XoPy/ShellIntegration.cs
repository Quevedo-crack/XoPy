using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace XoPy;

/// <summary>
/// Integración con Windows. XoPy ya NO añade entradas al menú contextual del Explorador
/// («Copiar con XoPy», «Mover con XoPy», «Pegar con XoPy», etc.): el usuario pidió que solo
/// aparezca «Pegar» y que lo haga XoPy directamente. La sustitución del copiador se hace con
/// Ctrl+V (ver <see cref="ShellPasteHook"/>), sin tocar el menú contextual.
/// Esta clase solo se encarga de limpiar las claves antiguas de versiones anteriores,
/// quitar los accesos de «Enviar a» y registrar la ruta de la aplicación.
/// </summary>
public static class ShellIntegration
{
    private const string ClassesRoot = @"Software\Classes";
    private const string AppPathKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\XoPy.exe";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    [DllImport("shell32.dll", EntryPoint = "SHChangeNotify")]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

    [DllImport("shell32.dll", EntryPoint = "SHChangeNotify", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(uint eventId, uint flags,
        [MarshalAs(UnmanagedType.LPWStr)] string item1, IntPtr item2);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibrary(string path);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr module);

    private delegate int RegisterDelegate();

    /// <summary>Claves de menú contextual de versiones anteriores, para borrarlas al actualizar.</summary>
    private static readonly string[] LegacyVerbKeys =
    {
        @"*\shell\XoPyCopy",
        @"*\shell\XoPyCopyTo",
        @"*\shell\XoPyMove",
        @"*\shell\XoPyMoveTo",
        @"*\shell\XoPyVerify",
        @"Directory\shell\XoPyCopy",
        @"Directory\shell\XoPyCopyTo",
        @"Directory\shell\XoPyMove",
        @"Directory\shell\XoPyMoveTo",
        @"Directory\shell\XoPyVerify",
        @"Directory\Background\shell\XoPyPaste",
        @"Directory\Background\shell\XoPyOpen",
        @"Directory\Background\shellex\ContextMenuHandlers\XoPyPaste",
        @"Directory\shellex\ContextMenuHandlers\XoPyPaste",
        @"*\shellex\ContextMenuHandlers\XoPyPaste",
        @"DesktopBackground\shellex\ContextMenuHandlers\XoPyPaste"
    };

    private const string LegacyPasteClsid = @"Software\Classes\CLSID\{3B1E92A7-7AD6-4E71-A218-75449CE13061}";

    /// <summary>Quedan claves antiguas del menú contextual (de una versión anterior).</summary>
    public static bool HasLegacyEntries()
    {
        try
        {
            foreach (var verb in LegacyVerbKeys)
            {
                using var key = Registry.CurrentUser.OpenSubKey(ClassesRoot + @"\" + verb);
                if (key is not null) return true;
            }
            using var clsid = Registry.CurrentUser.OpenSubKey(LegacyPasteClsid);
            if (clsid is not null) return true;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return false;
    }

    /// <summary>
    /// Aplica la integración con el Explorador. Con <paramref name="enabled"/> se deja XoPy
    /// como gestor de copias: NO se borra la extensión «Pegar» (eso la rompía y el Ctrl+V
    /// seguía siendo el de Windows, que es lo que el usuario notaba). Sin él se limpia todo.
    /// </summary>
    public static void Apply(bool enabled)
    {
        // COPIA PORTABLE: no crea nada en el Explorador (menú «Enviar a», extensión «Pegar», claves de
        // rutas de aplicación, indicador de copiador). Eso lo gestiona la copia INSTALADA. Antes, cada vez
        // que se abría el portable volvía a crear «Enviar a → XoPy» apuntando a su propio .exe: tras
        // desinstalar, el acceso seguía apareciendo y abría el portable.
        // Solo borra restos de versiones antiguas (Unregister solo toca las claves de menú antiguas).
        if (!EsCopiaInstalada())
        {
            try { Unregister(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            FileLog.Write("Copia portable: no se crea la integración con el Explorador.");
            return;
        }
        if (enabled)
        {
            // Se limpian las entradas de menú de versiones antiguas (el workflow de CI las
            // crea a propósito y comprueba que desaparecen), pero Unregister ya NO borra el
            // CLSID de la extensión «Pegar»: esa clave es la que hace funcionar Ctrl+V.
            try { RegisterAppPath(Application.ExecutablePath); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            try { SetDefaultCopierFlag(true); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            try { Unregister(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            // «Enviar a → XoPy»: se crea y se deja. Antes el arranque llamaba a Cleanup(),
            // que borraba el acceso, y por eso «Enviar a» no existía nunca.
            try { CreateSendToShortcut(); } catch (Exception ex) { FileLog.Write("No se pudo crear Enviar a: " + ex.Message); }
            try { EnsurePasteExtension(); } catch (Exception ex) { FileLog.Write("No se pudo registrar el Pegar: " + ex.Message); }
            try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            return;
        }

        Cleanup();
    }

    /// <summary>
    /// Deja registrada la extensión «Pegar» apuntando a la DLL que hay junto al ejecutable.
    /// Es idempotente: si el instalador ya la registró bien, no cambia nada.
    /// </summary>
    public static void EnsurePasteExtension()
    {
        // Solo la copia instalada registra la extensión (ver Apply).
        if (!EsCopiaInstalada()) return;
        var dll = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath) ?? string.Empty, "XoPyShell.dll");
        if (!File.Exists(dll)) return;

        // Se llama a DllRegisterServer de la propia DLL (registro COM oficial) y ADEMÁS se
        // escriben las claves a mano: el registro COM por sí solo no basta porque no cubre
        // todos los contextos del Explorador.
        RegisterComServer(dll);

        const string clsid = "{3B1E92A7-7AD6-4E71-A218-75449CE13061}";
        using (var key = Registry.CurrentUser.CreateSubKey(ClassesRoot + @"\CLSID\" + clsid))
            key?.SetValue(null, "XoPy Shell Extension");
        using (var key = Registry.CurrentUser.CreateSubKey(ClassesRoot + @"\CLSID\" + clsid + @"\InprocServer32"))
        {
            key?.SetValue(null, dll);
            key?.SetValue("ThreadingModel", "Apartment");
        }
        // «Pegar» debe salir con el clic derecho EN TODOS los contextos donde Windows lo
        // ofrece: dentro de una carpeta (fondo), sobre una carpeta, y en el escritorio.
        // Antes solo se registraba el fondo de carpeta: por eso al pegar en el escritorio o
        // con una carpeta seleccionada seguía copiando el de Windows.
        foreach (var context in new[]
                 {
                     @"Directory\Background\shellex\ContextMenuHandlers\XoPyPaste",
                     @"Directory\shellex\ContextMenuHandlers\XoPyPaste",
                     @"DesktopBackground\shellex\ContextMenuHandlers\XoPyPaste"
                 })
        {
            using var handlers = Registry.CurrentUser.CreateSubKey(ClassesRoot + @"\" + context);
            handlers?.SetValue(null, clsid);
        }
        // MANEJADOR DE ARRASTRAR Y SOLTAR. Así se le quita la copia al
        // Explorador desde hace más de diez años: Windows construye este menú también
        // cuando se suelta con el botón izquierdo (y al pegar dentro de una carpeta) y
        // ejecuta su elemento predeterminado. Al marcarlo nosotros, copia XoPy.
        foreach (var target in new[] { "Directory", "Drive", "Folder" })
        {
            using var handlers = Registry.CurrentUser.CreateSubKey(
                ClassesRoot + @"\" + target + @"\shellex\DragDropHandlers\XoPyCopier");
            handlers?.SetValue(null, clsid);
        }
        try
        {
            using var approved = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved");
            approved?.SetValue(clsid, "XoPy Pegar");
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        // Sin este aviso el Explorador sigue con la caché antigua y no muestra «Pegar»
        // hasta reiniciarlo a mano.
        try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        try { SHChangeNotify(0x00000004, 0, IntPtr.Zero, IntPtr.Zero); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>Ejecuta DllRegisterServer de la extensión; devuelve si lo consiguió.</summary>
    private static bool RegisterComServer(string dll)
    {
        var module = IntPtr.Zero;
        try
        {
            module = LoadLibrary(dll);
            if (module == IntPtr.Zero) return false;
            var address = GetProcAddress(module, "DllRegisterServer");
            if (address == IntPtr.Zero) return false;
            var register = Marshal.GetDelegateForFunctionPointer<RegisterDelegate>(address);
            return register() == 0;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return false;
        }
        finally
        {
            if (module != IntPtr.Zero) FreeLibrary(module);
        }
    }

    /// <summary>Borra las integraciones antiguas y registra la ruta de la aplicación.</summary>
    public static void Cleanup()
    {
        var exe = Application.ExecutablePath;
        try { RegisterAppPath(exe); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        try { SetDefaultCopierFlag(false); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        try { RemoveSendToShortcuts(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        try { Unregister(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        // Sin integración, XoPy no se mete en los arrastres del Explorador.
        foreach (var target in new[] { "Directory", "Drive", "Folder" })
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(
                    ClassesRoot + @"\" + target + @"\shellex\DragDropHandlers\XoPyCopier", false);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Deja escrito en el registro si XoPy es el gestor de copias predeterminado. Lo lee la
    /// extensión del Explorador (XoPyShell.dll) para decidir si quita el «Pegar» de Windows
    /// del menú contextual y pone el suyo en su sitio. Sin esta marca, la extensión no toca
    /// el menú del sistema.
    /// </summary>
    private static void SetDefaultCopierFlag(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\XoPy");
        key?.SetValue("DefaultCopier", enabled ? 1 : 0, RegistryValueKind.DWord);
    }

    private static void CreateSendToShortcut()
    {
        var folder = SendToFolder();
        Directory.CreateDirectory(folder);
        var shortcutPath = Path.Combine(folder, "XoPy.lnk");
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) throw new InvalidOperationException("Windows Script Host no está disponible.");
        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell is null) throw new InvalidOperationException("No se pudo crear el acceso directo.");
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = Application.ExecutablePath;
        shortcut.Arguments = "--ask-destination";
        shortcut.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath) ?? string.Empty;
        shortcut.Description = "Copiar elementos con XoPy a una carpeta elegida";
        shortcut.Save();
        try { Marshal.FinalReleaseComObject(shortcut); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        try { Marshal.FinalReleaseComObject(shell); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        NotifySendToFolder(folder);
    }

    private static string SendToFolder()
    {
        var shellFolder = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
        if (!string.IsNullOrWhiteSpace(shellFolder)) return shellFolder;
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
            throw new InvalidOperationException("No se encontró la carpeta de perfil para «Enviar a».");
        return Path.Combine(appData, "Microsoft", "Windows", "SendTo");
    }

    /// <summary>
    /// Quita «Enviar a → XoPy» cuando la integración se desactiva o se desinstala. Se revisan
    /// tanto la carpeta especial de Windows como la ruta de perfil equivalente; instaladores
    /// elevados o perfiles migrados pueden resolverlas de forma distinta. Se borra por
    /// nombre, no por destino: así también desaparecen accesos obsoletos que ya apuntan a un
    /// XoPy.exe desinstalado.
    /// </summary>
    public static void RemoveSendToShortcuts()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var profileSendTo = string.IsNullOrWhiteSpace(appData)
            ? string.Empty
            : Path.Combine(appData, "Microsoft", "Windows", "SendTo");
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.SendTo),
            profileSendTo
        }.Where(path => !string.IsNullOrWhiteSpace(path))
         .Distinct(StringComparer.OrdinalIgnoreCase)
         .ToList();

        foreach (var folder in folders)
        {
            var changed = false;
            try
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.EnumerateFiles(folder, "*.lnk"))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (!name.Contains("XoPy", StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(file); changed = true; }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                }
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

            if (changed) NotifySendToFolder(folder);
        }
    }

    private static void NotifySendToFolder(string folder)
    {
        // Notificar solo asociaciones no refresca la lista «Enviar a» ya abierta; actualizar
        // el propio directorio hace que Explorer deje de mostrar el .lnk borrado.
        try { SHChangeNotify(0x00001000, 0x0005, folder, IntPtr.Zero); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>Borra todas las claves de menú contextual de versiones anteriores.</summary>
    public static void Unregister()
    {
        foreach (var verb in LegacyVerbKeys)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(ClassesRoot + "\\" + verb, false); }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        // La clave CLSID de la extensión «Pegar» NO se borra aquí: es la que registra el
        // instalador y la que hace que Ctrl+V abra XoPy.
        // TAMPOCO se borra «Approved»: sin esa aprobación el Explorador NO muestra la entrada
        // «Pegar con XoPy» del menú contextual (por eso el pegado del menú no funcionaba y
        // acababa copiando Windows). Al desinstalar lo quita el instalador (UnregisterShellExtension).
    }

    /// <summary>
    /// Arranque de XoPy con Windows («Iniciar XoPy al encender el equipo»). Windows solo puede lanzar
    /// una aplicación de usuario cuando el usuario ha iniciado sesión: «al encender» significa eso.
    /// · Copia INSTALADA: tarea programada XoPyInicio con privilegios máximos (sin UAC). Con el arranque
    ///   activo se dispara al iniciar sesión; desactivado, queda con un disparador de fecha lejana para que
    ///   la instancia en segundo plano siga pudiendo arrancar sin UAC. Se crea si falta y se deja tal cual
    ///   si ya está bien.
    /// · Copia PORTABLE: entrada Run del usuario, SIN elevación, y solo si el usuario la activa (de fábrica
    ///   está desactivada). Al desactivarla se borra por completo: la entrada Run, su aprobación de «Inicio»
    ///   de Windows y cualquier entrada obsoleta que apunte a un XoPy.exe que ya no existe. Si hay una copia
    ///   instalada en este equipo, la portable no añade otra entrada: así no aparecen dos XoPy en «Inicio».
    ///   La portable nunca toca la tarea XoPyInicio, que es de la copia instalada.
    /// Devuelve false si Windows no permitió crear la tarea o la entrada.
    /// </summary>
    public static bool SetAutoStart(bool enabled)
    {
        var exe = Application.ExecutablePath;
        if (!EsCopiaInstalada())
            return enabled && !HayCopiaInstalada() ? AplicarEntradaPortable(exe) : QuitarEntradaPortable(exe);

        var stamp = (enabled ? "on|task|" : "off|task|") + exe;
        try
        {
            // Sello: si ya está aplicado con este mismo estado y el mismo ejecutable, solo hay que comprobar
            // que la tarea sigue existiendo. Así no se lanza schtasks en cada inicio.
            if (string.Equals(LeerSello(), stamp, StringComparison.Ordinal) && ComprobarTareaInstalada())
                return true;

            var ok = enabled ? AplicarTareaInstalada(exe) : QuitarTareaInstalada(exe);
            if (ok) GuardarSello(stamp);
            return ok;
        }
        catch (Exception ex)
        {
            FileLog.Write("Arranque con Windows: " + ex.Message);
            return false;
        }
    }

    /// <summary>¿Debe arrancar con Windows ESTA copia? Cada copia tiene su propia opción.</summary>
    public static bool ArranqueSolicitado(AppSettings settings) =>
        EsCopiaInstalada() ? settings.StartWithWindows : settings.PortableStartWithWindows;

    /// <summary>¿Hay una copia INSTALADA de XoPy en este equipo distinta de esta?</summary>
    public static bool HayCopiaInstalada()
    {
        try
        {
            var instalada = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "XoPy", "XoPy.exe");
            return File.Exists(instalada)
                   && !string.Equals(Path.GetFullPath(instalada), Path.GetFullPath(Application.ExecutablePath),
                       StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private const string ValorRun = "XoPy";

    // Windows guarda aquí si el usuario desactivó la entrada desde «Inicio» (Configuración o Administrador de tareas).
    private const string AprobadosRunKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>Copia portable: entrada Run de este ejecutable. Solo escribe si el valor no es ya el correcto.</summary>
    private static bool AplicarEntradaPortable(string exe)
    {
        try
        {
            var esperado = "\"" + exe + "\" --tray";
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            if (run is null) return false;
            if (!string.Equals(run.GetValue(ValorRun) as string, esperado, StringComparison.OrdinalIgnoreCase))
            {
                run.SetValue(ValorRun, esperado, RegistryValueKind.String);
                // Si Windows tenía desactivada la entrada, que vuelva a arrancar.
                QuitarAprobacionInicio();
            }
            return true;
        }
        catch (Exception ex)
        {
            FileLog.Write("Arranque con Windows (portable): " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Quita la entrada Run de ESTA copia portable: la que apunta a este ejecutable o a uno que ya no existe.
    /// Una entrada de OTRO XoPy que sí existe se deja en paz. Si ya no queda entrada, quita también su aprobación.
    /// </summary>
    private static bool QuitarEntradaPortable(string exe)
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            var valor = run?.GetValue(ValorRun) as string;
            if (valor is not null && EsEntradaNuestraOObsoleta(valor, exe))
            {
                run!.DeleteValue(ValorRun, false);
                valor = null;
            }
            if (valor is null) QuitarAprobacionInicio();
            return true;
        }
        catch (Exception ex)
        {
            FileLog.Write("Arranque con Windows (quitar entrada): " + ex.Message);
            return false;
        }
    }

    /// <summary>Entrada Run que apunta a este ejecutable, a uno que ya no existe o a una ruta vacía.</summary>
    private static bool EsEntradaNuestraOObsoleta(string valor, string exe)
    {
        var ruta = RutaDeEntradaRun(valor);
        if (string.IsNullOrEmpty(ruta)) return true;
        return string.Equals(ruta, exe, StringComparison.OrdinalIgnoreCase) || !File.Exists(ruta);
    }

    /// <summary>Ruta del ejecutable de un valor Run («"C:\...\XoPy.exe" --tray» o sin comillas).</summary>
    private static string RutaDeEntradaRun(string valor)
    {
        var texto = valor.Trim();
        if (texto.StartsWith('"'))
        {
            var fin = texto.IndexOf('"', 1);
            return fin > 1 ? texto.Substring(1, fin - 1) : string.Empty;
        }
        var espacio = texto.IndexOf(' ');
        return espacio > 0 ? texto.Substring(0, espacio) : texto;
    }

    /// <summary>Quita la aprobación de «Inicio» de XoPy (si Windows la tenía desactivada, la entrada no arrancaba).</summary>
    private static void QuitarAprobacionInicio()
    {
        try
        {
            using var aprobados = Registry.CurrentUser.OpenSubKey(AprobadosRunKey, writable: true);
            aprobados?.DeleteValue(ValorRun, false);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>Copia instalada: la tarea con el arranque activo (dispara al iniciar sesión).</summary>
    private static bool AplicarTareaInstalada(string exe)
    {
        LimpiarRunAntigua();
        var args = new List<string> { "/Create", "/TN", Ipc.TaskName, "/TR", "\"" + exe + "\" --tray", "/SC", "ONLOGON", "/RL", "HIGHEST", "/F" };
        return Ipc.RunSchtasks(args.ToArray());
    }

    /// <summary>Copia instalada: la tarea sigue existiendo, pero con un disparador de fecha lejana (no arranca sola).</summary>
    private static bool QuitarTareaInstalada(string exe)
    {
        LimpiarRunAntigua();
        var args = new List<string> { "/Create", "/TN", Ipc.TaskName, "/TR", "\"" + exe + "\" --tray", "/SC", "ONCE", "/ST", "00:00", "/SD", "01/01/2099", "/RL", "HIGHEST", "/F" };
        return Ipc.RunSchtasks(args.ToArray());
    }

    /// <summary>La entrada Run «XoPy» de versiones antiguas (la de la copia instalada pedía UAC): se borra.</summary>
    private static void LimpiarRunAntigua()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValorRun, false);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        QuitarAprobacionInicio();
    }

    /// <summary>¿Sigue existiendo la tarea? Si falta (la borró el usuario o el sistema), se vuelve a crear.</summary>
    private static bool ComprobarTareaInstalada() => Ipc.RunSchtasks("/Query", "/TN", Ipc.TaskName);

    private const string StampKey = @"Software\XoPy";

    private static string LeerSello(string nombre = "AutoStartStamp")
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StampKey, writable: false);
            return key?.GetValue(nombre) as string ?? string.Empty;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return string.Empty; }
    }

    private static void GuardarSello(string stamp, string nombre = "AutoStartStamp")
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(StampKey);
            key?.SetValue(nombre, stamp, RegistryValueKind.String);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Igual que <see cref="Apply"/>, pero solo trabaja si algo ha cambiado desde la última vez: versión de
    /// XoPy, ruta o fecha del ejecutable, o la opción. En un arranque normal no toca el registro ni llama al
    /// Explorador, así que XoPy abre más rápido. La primera vez (o tras actualizar) sí aplica todo.
    /// </summary>
    public static void ApplyIfChanged(bool enabled)
    {
        var exe = Application.ExecutablePath;
        long mtime = 0;
        try { mtime = File.GetLastWriteTimeUtc(exe).Ticks; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        var stamp = Application.ProductVersion + "|" + (enabled ? "on" : "off") + "|" + exe + "|" + mtime;
        if (string.Equals(LeerSello("ShellStamp"), stamp, StringComparison.Ordinal)) return;
        Apply(enabled);
        GuardarSello(stamp, "ShellStamp");
    }

    /// <summary>true si el ejecutable está en Archivos de programa (instalación, no portable).</summary>
    /// <summary>
    /// true si esta copia es la INSTALADA: está en Archivos de programa o junto a su desinstalador
    /// (el instalador siempre deja «unins*.exe» en su carpeta, aunque el usuario elija otra ruta).
    /// La copia portable no tiene desinstalador, así que no toca el Explorador.
    /// </summary>
    public static bool EsCopiaInstalada()
    {
        if (EsRutaInstalada(Application.ExecutablePath,
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)))
            return true;
        try
        {
            var carpeta = Path.GetDirectoryName(Application.ExecutablePath);
            return !string.IsNullOrEmpty(carpeta) && Directory.EnumerateFiles(carpeta, "unins*.exe").Any();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    /// <summary>Pura: ¿el ejecutable está dentro de alguna de las carpetas de programas indicadas?</summary>
    internal static bool EsRutaInstalada(string exe, params string[] raicesDeProgramas)
    {
        try
        {
            var carpeta = Path.GetFullPath(exe).TrimEnd('\\') + "\\";
            foreach (var raiz in raicesDeProgramas)
            {
                if (!string.IsNullOrEmpty(raiz) && carpeta.StartsWith(raiz.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return false;
    }

    private static void RegisterAppPath(string exe)
    {
        using var key = Registry.CurrentUser.CreateSubKey(AppPathKey);
        if (key is null) return;
        key.SetValue(null, exe);
        key.SetValue("Path", Path.GetDirectoryName(exe) ?? string.Empty);
    }

    /// <summary>Ruta del ejecutable actual, útil para diagnósticos de la integración.</summary>
    public static string ExecutablePath => Application.ExecutablePath;
}
