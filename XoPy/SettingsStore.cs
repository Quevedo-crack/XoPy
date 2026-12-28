using System.Text;
using System.Text.Json;

namespace XoPy;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string DataFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XoPy");
    public string SettingsFile => Path.Combine(DataFolder, "settings.json");
    public string HistoryFile => Path.Combine(DataFolder, "history.json");
    public string LastQueueFile => Path.Combine(DataFolder, "ultima-cola.xopyq");

    public AppSettings Load()
    {
        AppSettings settings = new();
        var migrated = false;
        try
        {
            if (File.Exists(SettingsFile))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile));
                if (loaded is not null) settings = loaded;
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            // Un archivo de configuración dañado no debe impedir que la aplicación arranque.
        }

        if (settings.SettingsVersion < 1)
        {
            // En 2.4.0 se podía quedar oculta en bandeja al cerrar o arrancar; al actualizar,
            // la primera apertura vuelve a ser visible y el cierre normal termina la aplicación.
            settings.MinimizeToTray = false;
            settings.StartMinimized = false;
            settings.CollapseJobs = true;
            settings.SettingsVersion = 1;
            migrated = true;
        }

        if (settings.SettingsVersion < 2)
        {
            // 2.5.6: la ventana se ocultaba sola al terminar cada copia y el usuario lo vivía
            // como que «se cierra y se vuelve a abrir». Se deja visible por defecto; quien
            // la quiera ocultar lo marca en Preferencias.
            settings.CloseWhenDone = false;
            settings.SettingsVersion = 2;
            migrated = true;
        }

        if (settings.SettingsVersion < 3)
        {
            // 2.5.6: el historial de listas arranca a la vista y se puede ocultar con un botón;
            // el usuario lo pedía «ocultable y mostrable» sin depender del menú.
            settings.ShowJobs = true;
            settings.CollapseJobs = false;
            settings.SettingsVersion = 3;
            migrated = true;
        }

        if (settings.SettingsVersion < 4)
        {
            // Fusión con FlashCopyPro: pegar empieza SOLO, sin cuadro intermedio, y la lista
            // arranca visible enseñando la ruta completa de cada archivo.
            settings.AskWhenPasting = false;
            settings.ShowFullPath = true;
            settings.ShowList = true;
            settings.SettingsVersion = 4;
            migrated = true;
        }

        if (settings.SettingsVersion < 5)
        {
            // La copia se había vuelto mucho más lenta: el multihilo venía encendido y
            // copiar cuatro archivos a la vez en el mismo disco (o en un disco duro
            // normal) es más lento que copiarlos de uno en uno. Vuelve a apagarse.
            settings.MultiThreadCopy = false;
            settings.SettingsVersion = 5;
            migrated = true;
        }

        if (settings.SettingsVersion < 6)
        {
            // Cerrar la ventana NO debe cerrar XoPy: se queda junto al reloj, como
            // Venía apagado en algunas instalaciones y la X
            // mataba el programa entero (y con él el interceptor de Ctrl+V).
            settings.MinimizeToTray = true;
            // La ventana se abre en su tamaño normal, nunca maximizada de salida.
            settings.WindowMaximized = false;
            settings.SettingsVersion = 6;
            migrated = true;
        }

        if (settings.SettingsVersion < 7)
        {
            // XoPy ABRE SIEMPRE EN FORMATO REDUCIDO (solo la barra y el progreso), que es
            // como lo quiere el usuario desde el principio. La lista completa se saca con
            // el botón «Mostrar lista» o con F9 cuando hace falta.
            settings.WindowMode = 0;
            settings.CompactView = true;
            settings.ShowList = false;
            settings.SettingsVersion = 7;
            migrated = true;
        }

        if (settings.SettingsVersion < 8)
        {
            // LA COPIA TIENE QUE IR LO MÁS RÁPIDA POSIBLE. Copiar de uno en uno dejaba los
            // discos rápidos a un tercio de su velocidad (25 MB/s en un disco que da 100).
            // Ahora se copian VARIOS ARCHIVOS A LA VEZ y el número lo decide XoPy mirando
            // los discos: uno solo dentro de un disco mecánico —donde el paralelo estorba—
            // y hasta ocho entre discos rápidos distintos.
            settings.MultiThreadCopy = true;
            if (settings.Parallelism < 4) settings.Parallelism = 4;
            settings.SettingsVersion = 8;
            migrated = true;
        }

        if (settings.SettingsVersion < 9)
        {
            // 2.7.8: al terminar una copia suena un aviso. Antes la opción existía pero
            // venía apagada, así que no sonaba nunca y el usuario no sabía que estaba ahí.
            settings.PlaySoundWhenDone = true;
            settings.SettingsVersion = 9;
            migrated = true;
        }

        if (settings.SettingsVersion < 10)
        {
            // Al pegar mientras hay otra transferencia, mostrar por defecto las listas
            // activas/en pausa y la opción de abrir una nueva. El ajuste anterior se
            // introdujo con el valor contrario y dejaba el pegado en selección automática,
            // justo el diálogo que el usuario echaba en falta. Sigue siendo desactivable.
            settings.AskWhenPasting = true;
            settings.SettingsVersion = 10;
            migrated = true;
        }

        if (settings.SettingsVersion < 11)
        {
            // Los anchos que el usuario arrastró en versiones anteriores quedaban fijados para siempre y
            // el ajuste automático de columnas no se veía. Una sola vez se vuelve al reparto automático;
            // a partir de ahora, lo que arrastre el usuario sí se guarda.
            settings.ColumnWidths = new List<int>();
            settings.SettingsVersion = 11;
            migrated = true;
        }

        if (settings.SettingsVersion < 12)
        {
            // «Saltar permisos» estaba activado por defecto: leer con privilegios de copia de seguridad sin
            // preguntar. Ahora va desactivado; se vuelve a activar a mano si hace falta.
            settings.CopyLockedFiles = false;
            settings.SettingsVersion = 12;
            migrated = true;
        }

        // 3.1.9: «Trabajos activos como máximo» (listas) y «Archivos a la vez» (hilos de cada copia) eran
        // el mismo campo. Las versiones anteriores no guardaban el de listas: se parte del valor por defecto
        // y «Parallelism» conserva los hilos por copia que ya tenía el usuario.
        if (settings.SettingsVersion < 13)
        {
            settings.MaxActiveJobs = 2;
            settings.SettingsVersion = 13;
            migrated = true;
        }
        settings.MaxActiveJobs = Math.Clamp(settings.MaxActiveJobs, 1, 32);

        settings.Favorites ??= new List<string>();
        settings.FinishSoundFile ??= string.Empty;
        settings.ColumnWidths ??= new List<int>();
        // Siete columnas exactas: si el archivo viene de una versión con otro número, se
        // ajusta en vez de reventar al leerlo.
        while (settings.ColumnWidths.Count < 7) settings.ColumnWidths.Add(0);
        if (settings.ColumnWidths.Count > 7) settings.ColumnWidths = settings.ColumnWidths.Take(7).ToList();
        for (var index = 0; index < 7; index++)
            settings.ColumnWidths[index] = Math.Clamp(settings.ColumnWidths[index], 0, 4000);
        settings.ListPanelWidth = Math.Clamp(settings.ListPanelWidth, 0, 2000);
        settings.ExpandedWidth = Math.Clamp(settings.ExpandedWidth, 0, 20000);
        settings.ExtraDestinations ??= new List<string>();
        settings.ExtraDestinations = settings.ExtraDestinations
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (settings.Favorites.Count == 0)
        {
            settings.Favorites.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            settings.Favorites.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            settings.Favorites.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            settings.Favorites.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            settings.Favorites.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        }

        // El destino NO se rellena solo. Siempre queda vacío al arrancar: así XoPy pregunta
        // a dónde copiar en lugar de usar una carpeta heredada (el escritorio, «Descargas»…,
        // que era justo lo que hacía copiar al sitio equivocado sin preguntar).
        settings.Destination = string.Empty;

        settings.Parallelism = Math.Clamp(settings.Parallelism, 1, 16);
        settings.BufferKiB = Math.Clamp(settings.BufferKiB, 64, 8192);
        // Límite de velocidad RETIRADO (3.0.8): XoPy copia siempre a la máxima velocidad. Un valor
        // guardado de versiones anteriores se ignora.
        settings.SpeedLimitMiB = 0;
        settings.RetryCount = Math.Clamp(settings.RetryCount, 0, 20);
        settings.SecureDeletePasses = Math.Clamp(settings.SecureDeletePasses, 0, 7);
        if (migrated) Save(settings);
        return settings;
    }

    /// <summary>
    /// Escribe en un archivo temporal y lo cambia por el bueno de una sola vez. Si la luz se va o el
    /// equipo se apaga a mitad, el archivo anterior sigue intacto (antes se truncaba y se perdía todo).
    /// </summary>
    internal static void WriteAtomic(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            // Se escribe y se vacía a DISCO antes de sustituir: si la luz se corta a mitad, el archivo
            // bueno anterior sigue intacto (el cambio solo se hace con el nuevo ya completo y guardado).
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
                writer.Flush();
                stream.Flush(true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
    }

    /// <summary>Cerrojo de los archivos de datos (preferencias e historial): un guardado no se cruza con otro.</summary>
    private static readonly object ArchivosGate = new();

    public void Save(AppSettings settings)
    {
        lock (ArchivosGate)
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                WriteAtomic(SettingsFile, JsonSerializer.Serialize(settings, JsonOptions));
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
                // Silencioso: guardar preferencias nunca debe bloquear la interfaz.
            }
        }
    }

    /// <summary>
    /// true si el último LoadHistory encontró un historial que no se puede leer. Antes se devolvía vacío sin
    /// más y el siguiente guardado lo SOBRESCRIBÍA: el historial dañado se perdía. Ahora se conserva una copia
    /// («history.json.roto-…») antes de cualquier escritura y la ventana lo avisa en la barra de estado.
    /// </summary>
    public static bool HistorialRoto { get; private set; }

    public List<HistoryEntry> LoadHistory()
    {
        try
        {
            if (!File.Exists(HistoryFile)) return new List<HistoryEntry>();
            var lista = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(HistoryFile)) ?? new List<HistoryEntry>();
            HistorialRoto = false;
            return lista;
        }
        catch (Exception errorIgnorado)
        {
            Ignorados.Registrar(errorIgnorado);
            HistorialRoto = true;
            CopiarHistorialRoto();
            return new List<HistoryEntry>();
        }
    }

    /// <summary>Copia el historial ilegible a un archivo aparte (una vez por segundo como mucho) para no perderlo.</summary>
    private void CopiarHistorialRoto()
    {
        try
        {
            if (!File.Exists(HistoryFile)) return;
            var copia = HistoryFile + ".roto-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            if (!File.Exists(copia)) File.Copy(HistoryFile, copia);
            FileLog.Write("Historial ilegible: se conserva una copia en " + copia);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>Número máximo de entradas del historial. Es la ÚNICA cifra: guardar y añadir usan la misma.</summary>
    public const int HistoryLimit = 300;

    public void SaveHistory(IEnumerable<HistoryEntry> entries)
    {
        lock (ArchivosGate)
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                WriteAtomic(HistoryFile, JsonSerializer.Serialize(entries.Take(HistoryLimit).ToList(), JsonOptions));
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
                // El historial es opcional.
            }
        }
    }

    /// <summary>
    /// Añade una entrada. Es leer-modificar-escribir: dos listas que terminan a la vez no pueden
    /// intercalarse (antes una de las dos entradas se perdía). El cerrojo cubre también el guardado.
    /// </summary>
    public void AppendHistory(HistoryEntry entry)
    {
        lock (ArchivosGate)
        {
            try
            {
                var history = LoadHistory();
                history.Insert(0, entry);
                Directory.CreateDirectory(DataFolder);
                WriteAtomic(HistoryFile, JsonSerializer.Serialize(history.Take(HistoryLimit).ToList(), JsonOptions));
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
                // El historial es opcional.
            }
        }
    }
}
