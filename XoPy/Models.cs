using System.IO;
using System.Threading;
using System.Text;
using System.Text.Json.Serialization;

namespace XoPy;

public enum OperationType { Copy = 0, Move = 1, Delete = 2, Test = 3 }

public enum ItemKind { File = 0, Folder = 1, DirectoryEntry = 2 }

/// <summary>Decisión del usuario cuando el destino no tiene espacio suficiente.</summary>
public enum FreeSpaceMode
{
    Ignore,
    FitOnly,
    Cancel
}

public enum ItemState { Pending = 0, Measuring = 1, Running = 2, Paused = 3, Verifying = 4, Completed = 5, Failed = 6, Skipped = 7, Cancelled = 8 }

/// <summary>
/// Las tres pestañas de la lista de copia. «Finalizados» es SOLO lo copiado de verdad:
/// lo que por lo que sea no se copió (fallos, cancelados, saltados) se va a «Errores».
/// </summary>
public enum QueueView { Queued = 0, Finished = 1, Errors = 2 }

public enum ConflictPolicy
{
    Ask = 0,
    Overwrite = 1,
    Skip = 2,
    Rename = 3,
    OverwriteOlder = 4,
    OverwriteSmaller = 5
}

public enum ErrorPolicy { Ask = 0, Retry = 1, Skip = 2, Abort = 3 }

public enum VerifyAlgorithm { None = 0, Crc32 = 1, Md5 = 2, Sha1 = 3, Sha256 = 4, Sha512 = 5 }

/// <summary>Motor que hace la copia de cada archivo.</summary>
public enum CopyEngineKind
{
    /// <summary>CopyFileExW de Windows: rápido, con pausa, saltar y límite de velocidad.</summary>
    Native = 0,
    /// <summary>Lectura/escritura propia con búfer configurable.</summary>
    Managed = 1,
    /// <summary>Robocopy de Windows: muy rápido con muchos archivos, redes y rutas largas.</summary>
    Robocopy = 2
}

public sealed class TransferItem
{
    // ORDEN INICIAL (3.1.4): número de llegada del elemento a la lista, en el orden en que se creó.
    // Es el orden en que se añadieron los archivos y NO cambia al ordenar: sirve de desempate
    // estable y para volver al orden original («Orden inicial de la lista»). No se guarda en las
    // listas: al cargarlas, el orden del fichero se vuelve a numerar en el orden de lectura.
    // 3.1.4: ahora SÍ se guarda (HistoryItem.Llegada) y al cargar se recupera con RestaurarLlegada, para que
    // «Orden inicial» vuelva al orden original también en listas guardadas y en el historial.
    private static long _ultimaLlegada;
    [JsonIgnore]
    public long Llegada { get; private set; } = Interlocked.Increment(ref _ultimaLlegada);

    /// <summary>
    /// Devuelve al elemento su número de llegada guardado. El contador global se sube por encima, para que los
    /// elementos creados después no queden por debajo de los restaurados.
    /// </summary>
    internal void RestaurarLlegada(long valor)
    {
        if (valor <= 0) return;
        Llegada = valor;
        long actual;
        do
        {
            actual = Interlocked.Read(ref _ultimaLlegada);
            if (actual >= valor) break;
        }
        while (Interlocked.CompareExchange(ref _ultimaLlegada, valor, actual) != actual);
    }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ParentId { get; set; }
    public int Depth { get; set; }
    public ItemKind Kind { get; set; } = ItemKind.File;
    public string SourcePath { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string DestinationPath { get; set; } = string.Empty;

    /// <summary>
    /// Carpeta de destino PROPIA de este elemento (2.8.4). Lo que se añade a una lista que ya copia
    /// con otro destino va a esta carpeta, sin cambiar la de la lista. Si está vacía, manda la
    /// carpeta de su carpeta padre o, en último caso, la de la lista.
    /// </summary>
    public string? DestinationRoot { get; set; }

    /// <summary>
    /// EN ESPERA (3.1.8): el elemento estaba en la lista SIN destino cuando la lista recibió el suyo. No se
    /// copia hasta que se le elija carpeta, y no hereda ni la carpeta ni la acción de lo añadido después.
    /// Solo vive en la sesión (no se guarda en el historial).
    /// </summary>
    public bool EsperaDestino { get; set; }
    public OperationType Operation { get; set; }

    /// <summary>
    /// Operación que el usuario eligió para ESTE elemento al añadirlo a una lista que ya
    /// estaba copiando o en pausa (p. ej. un archivo cortado que entra en una lista de copias).
    /// Se conserva hasta que el elemento se completa; si es null, manda la operación de la tanda.
    /// </summary>
    public OperationType? RequestedOperation { get; set; }

    /// <summary>
    /// Destinos que ESTE elemento ha escrito en la tanda actual. Un corte del mismo archivo en la
    /// misma lista espera a estas copias y, en los destinos ya escritos, solo quita el origen.
    /// </summary>
    [JsonIgnore]
    public List<string>? CopiedTargets { get; set; }

    public long SizeBytes { get; set; }
    public long TransferredBytes { get; set; }
    public ItemState State { get; set; } = ItemState.Pending;
    public string? Error { get; set; }
    public string? CurrentFile { get; set; }
    public string? HashSource { get; set; }
    public string? HashTarget { get; set; }
    public bool SizeKnown { get; set; } = true;
    public bool IsExpanded { get; set; } = true;

    [JsonIgnore]
    public bool IsFolder => Kind == ItemKind.Folder;

    /// <summary>Nombre visible. Se puede cambiar desde la lista (el archivo del disco no se toca).</summary>
    private string? _displayName;

    [JsonIgnore]
    public string Name
    {
        get => string.IsNullOrEmpty(_displayName)
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(SourcePath))
            : _displayName!;
        set => _displayName = string.IsNullOrWhiteSpace(value) ? null : value;
    }

    [JsonIgnore]
    public double Percent
    {
        get
        {
            if (State == ItemState.Completed) return 100;
            if (Kind == ItemKind.Folder) return 0;
            if (SizeBytes <= 0) return 0;
            return Math.Clamp(TransferredBytes * 100d / SizeBytes, 0, 100);
        }
    }

    /// <summary>
    /// 3.1.5: el usuario ha pedido «Saltar» sobre el archivo abierto. Mientras el motor lo suelta
    /// (también en pausa), la fila dice «Saltando…» en vez de «En pausa» o «Copiando». No se guarda.
    /// </summary>
    [JsonIgnore]
    public bool SaltoPedido { get; set; }

    [JsonIgnore]
    public string StateText => (SaltoPedido && (State is ItemState.Running or ItemState.Paused or ItemState.Verifying or ItemState.Measuring))
        ? "Saltando…"
        : TextoDeEstado;

    [JsonIgnore]
    private string TextoDeEstado => State switch
    {
        // UN SOLO NOMBRE PARA UN SOLO ESTADO. Las carpetas ponían «En cola» y los archivos
        // «Pendiente» para decir exactamente lo mismo —esperando turno—, y el usuario
        // preguntó en qué se diferenciaban. En nada: ahora las dos cosas dicen «En cola»
        // (las carpetas añaden «· N», que son los archivos que llevan dentro).
        ItemState.Pending => "En cola",
        ItemState.Measuring => "Analizando…",
        ItemState.Running => Operation switch
        {
            OperationType.Move => "Moviendo",
            OperationType.Delete => "Eliminando",
            OperationType.Test => "Verificando",
            _ => "Copiando"
        },
        ItemState.Paused => "En pausa",
        ItemState.Verifying => "Verificando",
        ItemState.Completed => Operation switch
        {
            OperationType.Move => "Movido",
            OperationType.Delete => "Eliminado",
            OperationType.Test => "Correcto",
            _ => "Copiado"
        },
        ItemState.Failed => "Error",
        ItemState.Skipped => "Omitido",
        ItemState.Cancelled => "Cancelado",
        _ => "En cola"
    };

    [JsonIgnore]
    public string SizeText => Kind == ItemKind.Folder
        ? (SizeKnown ? Format.Bytes(SizeBytes) : "—")
        : Format.Bytes(SizeBytes);

}

public sealed class HistoryEntry
{
    public DateTime FinishedAt { get; set; } = DateTime.Now;
    public OperationType Operation { get; set; }

    /// <summary>La lista copió y movió a la vez (lo cortado se movió y lo demás se copió).</summary>
    public bool Mixed { get; set; }

    public string Destination { get; set; } = string.Empty;
    public int FileCount { get; set; }
    public long Bytes { get; set; }
    public double Seconds { get; set; }
    public int Errors { get; set; }

    /// <summary>
    /// DE DÓNDE SALIÓ LA COPIA. Con esto el historial deja de ser un papel para mirar: la
    /// entrada se puede DEVOLVER A TRABAJOS tal cual (misma carpeta de destino, mismos
    /// archivos) y seguir donde se quedó. Es lo que el usuario pidió al detener una copia.
    /// </summary>
    public List<string> Sources { get; set; } = new();

    /// <summary>
    /// Qué orígenes de «Sources» se copiaron ENTEROS. Al devolver la lista a Trabajos se
    /// recuperan TODOS los de la lista, pero estos entran ya como terminados (en Finalizados)
    /// y no se vuelven a copiar ni se duplican en el destino.
    /// </summary>
    public List<string> Finished { get; set; } = new();

    /// <summary>Orígenes que tenían algún archivo con error al terminar (2.8.4).</summary>
    public List<string> Failed { get; set; } = new();

    /// <summary>
    /// Destino PROPIO de algunos orígenes (los que se añadieron con «otra carpeta»), por ruta de origen.
    /// Al devolver la copia a Trabajos cada uno vuelve a su carpeta y no a la de la lista.
    /// Vacío en las entradas anteriores a esta versión.
    /// </summary>
    public Dictionary<string, string> DestinationsBySource { get; set; } = new(System.StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Archivos YA COPIADOS de carpetas que no llegaron a terminarse (la parada cortó en medio). Al
    /// devolver la copia «tal como quedó» entran como terminados: aparecen en Finalizados y no se
    /// vuelven a copiar. Vacío si la carpeta ya estaba entera en «Finished».
    /// </summary>
    public List<string> FinishedFiles { get; set; } = new();

    /// <summary>
    /// Archivos CANCELADOS por la parada (estado «Sin copiar»). Al devolver «tal como quedó» vuelven
    /// cancelados, no como pendientes: la lista de no copiados es la misma que había al parar.
    /// </summary>
    public List<string> CancelledFiles { get; set; } = new();

    /// <summary>Archivos SALTADOS a propósito (estado «Sin copiar»). Igual que los cancelados.</summary>
    public List<string> SkippedFiles { get; set; } = new();

    /// <summary>Nombre que tenía la lista, para reconocerla en el historial.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// CADA ELEMENTO de la lista tal como quedó al parar o terminar (identificador, padre, origen, destino
    /// propio, operación y estado). «Tal como quedó» lo restaura EXACTO: mismo número de archivos, cada uno en
    /// su estado y con su destino. Vacío en las entradas anteriores: entonces se usa el camino antiguo.
    /// </summary>
    public List<HistoryItem> Items { get; set; } = new();

    /// <summary>Archivos que quedaron SIN copiar cuando la lista salió de TRABAJOS.</summary>
    public int Pending { get; set; }

    /// <summary>La copia no terminó: la paró el usuario con «Detener».</summary>
    public bool Stopped { get; set; }

    /// <summary>
    /// Archivos OMITIDOS a propósito: los que ya estaban en el destino y se mandó saltar.
    /// Se guarda aparte de <see cref="Errors"/> porque omitir no es fallar: el usuario se
    /// quejó de que el historial le contaba como errores los archivos que él mismo había
    /// mandado saltar.
    /// </summary>
    public int Skipped { get; set; }

    /// <summary>¿Se puede devolver a TRABAJOS? Solo si quedó apuntado de dónde salía.</summary>
    [JsonIgnore]
    public bool CanRestore => Sources.Count > 0;

    [JsonIgnore]
    public double BytesPerSecond => Seconds > 0.05 ? Bytes / Seconds : 0;

    [JsonIgnore]
    public string OperationText => Mixed ? "Copiar y mover" : Operation switch
    {
        OperationType.Move => "Mover",
        OperationType.Delete => "Eliminar",
        OperationType.Test => "Verificar",
        _ => "Copiar"
    };

    /// <summary>
    /// EL RESULTADO DE VERDAD, con las tres cifras separadas: lo que se copió, lo que se
    /// omitió y los errores reales. Antes ponía «Correcto» o «7 errores» y ya está, así
    /// que una copia con 200 archivos saltados a propósito salía como si hubiera fallado.
    /// </summary>
    [JsonIgnore]
    public string ResultText
    {
        get
        {
            var partes = new List<string>();
            if (Stopped) partes.Add("Detenida");
            else if (Errors == 0 && Pending == 0) partes.Add("Correcto");
            if (Errors > 0) partes.Add(Format.Plural(Errors, "error", "errores"));
            if (Skipped > 0) partes.Add(Skipped == 1 ? "1 omitido" : $"{Skipped} omitidos");
            var faltan = Math.Max(0, Pending - Skipped);
            if (faltan > 0) partes.Add($"faltan {faltan}");
            return partes.Count == 0 ? "Correcto" : string.Join(" · ", partes);
        }
    }

    /// <summary>Qué se estaba copiando: el nombre de la lista o el del primer origen.</summary>
    [JsonIgnore]
    public string WhatText
    {
        get
        {
            var primero = Sources.Count > 0 ? NameOf(Sources[0]) : string.Empty;
            if (Sources.Count > 1) return $"{primero} y {Sources.Count - 1} más";
            if (primero.Length > 0) return primero;
            return string.IsNullOrWhiteSpace(Name) ? "—" : Name;
        }
    }

    /// <summary>De dónde salía: la carpeta que contiene el primer origen.</summary>
    [JsonIgnore]
    public string SourceText
    {
        get
        {
            if (Sources.Count == 0) return "—";
            try
            {
                var carpeta = Path.GetDirectoryName(Sources[0]);
                if (!string.IsNullOrWhiteSpace(carpeta)) return carpeta;
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            return Sources[0];
        }
    }

    private static string NameOf(string path)
    {
        try
        {
            var limpio = path.TrimEnd('\\', '/');
            var nombre = Path.GetFileName(limpio);
            return string.IsNullOrWhiteSpace(nombre) ? limpio : nombre;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return path; }
    }

    /// <summary>Todo lo que no cabe en las columnas, para el globo de ayuda de la fila.</summary>
    [JsonIgnore]
    public string Tooltip
    {
        get
        {
            var texto = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(Name)) texto.AppendLine($"Lista: {Name}");
            texto.AppendLine($"{OperationText} · {FinishedAt:dd/MM/yyyy HH:mm} · {Format.Duration(TimeSpan.FromSeconds(Seconds))}");
            if (Sources.Count > 0)
            {
                texto.AppendLine();
                texto.AppendLine(Sources.Count == 1 ? "Origen:" : $"Orígenes ({Sources.Count}):");
                foreach (var source in Sources.Take(12)) texto.AppendLine("   " + source);
                if (Sources.Count > 12) texto.AppendLine($"   …y {Sources.Count - 12} más");
            }
            texto.AppendLine();
            texto.AppendLine("Destino:");
            texto.AppendLine("   " + Destination);
            texto.AppendLine();
            texto.Append($"{Format.Files(FileCount)} · {Format.Bytes(Bytes)} · {Format.Speed(BytesPerSecond)}");
            if (Errors > 0) texto.Append($" · {Format.Plural(Errors, "error", "errores")}");
            if (Skipped > 0) texto.Append($" · {Skipped} omitidos (ya estaban o los mandaste saltar)");
            if (Stopped) texto.Append(Pending > 0
                ? $"\nDetenida por ti: faltaban {Pending}. Se puede devolver a Trabajos y seguir donde se quedó."
                : "\nDetenida por ti. Se puede devolver a Trabajos.");
            return texto.ToString();
        }
    }

    [JsonIgnore]
    public string Summary => $"{FinishedAt:yyyy-MM-dd HH:mm}  ·  {OperationText}  ·  {Format.Files(FileCount)}  ·  {Format.Bytes(Bytes)}  ·  {Format.Speed(BytesPerSecond)}  ·  {ResultText}";
}

public sealed class AppSettings
{
    /// <summary>Versión de esquema para migraciones de preferencias entre versiones.</summary>
    public int SettingsVersion { get; set; }
    public string Destination { get; set; } = string.Empty;
    public bool DarkTheme { get; set; } = true;
    public ConflictPolicy Conflict { get; set; } = ConflictPolicy.Ask;
    public ErrorPolicy OnError { get; set; } = ErrorPolicy.Retry;
    public VerifyAlgorithm Verify { get; set; } = VerifyAlgorithm.Sha256;
    public bool VerifyAfterCopy { get; set; }
    public int RetryCount { get; set; } = 3;
    /// <summary>Archivos a la vez DENTRO de cada copia (hilos del motor). Lo que escribe «Archivos a la vez».</summary>
    public int Parallelism { get; set; } = 4;
    /// <summary>Listas (copias) que pueden correr a la vez desde la cola. Lo que escribe «Trabajos activos como máximo».</summary>
    public int MaxActiveJobs { get; set; } = 2;
    /// <summary>
    /// Copiar varios archivos a la vez. Lo decide el USUARIO en cualquier tipo de disco; el número
    /// es el de Preferencias («Archivos a la vez»). Se apaga o enciende desde el botón del rayo de
    /// la barra o desde Opciones.
    /// </summary>
    public bool MultiThreadCopy { get; set; } = true;

    /// <summary>
    /// Multihilo AUTOMÁTICO (por defecto): XoPy recomienda según los discos y lo aplica. El botón del rayo
    /// lo cambia en un ciclo: Automático → Sí → No → Automático. «Sí» y «No» mandan sobre la recomendación.
    /// Con este valor en falso, MultiThreadCopy es la elección manual.
    /// </summary>
    public bool MultiThreadAuto { get; set; } = true;

    public int BufferKiB { get; set; } = 4096;
    public int SpeedLimitMiB { get; set; }
    public bool PreserveTimestamps { get; set; } = true;
    public bool UseRecycleBin { get; set; } = true;
    /// <summary>
    /// Cerrar con la X deja XoPy junto al reloj en lugar de terminar el proceso, como hacen
    /// Está ACTIVADO por defecto: el usuario pidió expresamente que
    /// al cerrar no se cierre del todo, sino que quede esperando con su icono.
    /// </summary>
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>Mostrar la barra de menús superior (Archivo/Transferencia/Cola…).</summary>
    public bool ShowMenuBar { get; set; }


    /// <summary>Ya se explicó una vez que XoPy queda en la bandeja al cerrar.</summary>
    public bool TrayHintShown { get; set; }
    public bool StartWithWindows { get; set; }
    /// <summary>
    /// Arranque con Windows de la copia PORTABLE. Es aparte de <see cref="StartWithWindows"/> (que es de la
    /// copia instalada) porque la configuración se comparte entre las dos. De fábrica, desactivado.
    /// </summary>
    public bool PortableStartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    /// <summary>
    /// Un sonido al terminar la copia. ENCENDIDO de fábrica: el usuario lo echó en falta
    /// («ahora cuando termina de copiar no hace ningún sonido»). Se apaga en Preferencias.
    /// </summary>
    public bool PlaySoundWhenDone { get; set; } = true;

    /// <summary>
    /// Archivo .wav que suena al terminar. Vacío = el sonido del sistema (el mismo que usa
    /// Windows para los avisos). Se elige en Preferencias.
    /// </summary>
    public string FinishSoundFile { get; set; } = string.Empty;
    public bool OpenDestinationWhenDone { get; set; }
    // Falso por defecto: la ventana no debe desaparecer sola al terminar una copia (el
    // usuario la percibía como «se cierra y se vuelve a abrir»). Se activa en Preferencias.
    public bool CloseWhenDone { get; set; }
    public bool ShutdownWhenDone { get; set; }
    public bool ExplorerIntegration { get; set; }
    public bool ConfirmDelete { get; set; } = true;
    public bool ShowHashes { get; set; } = true;
    // Desactivado por defecto: con esto activo XoPy lee con privilegios de copia de seguridad (salta los permisos
    // NTFS). Solo se usa si el usuario lo activa a sabiendas.
    public bool CopyLockedFiles { get; set; } = false;
    public bool ResumePartials { get; set; } = true;
    public CopyEngineKind Engine { get; set; } = CopyEngineKind.Native;
    public int SecureDeletePasses { get; set; }
    public bool WriteChecksumFile { get; set; }
    public List<string> ExtraDestinations { get; set; } = new();
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }
    public int WindowX { get; set; } = int.MinValue;
    public int WindowY { get; set; } = int.MinValue;
    public bool WindowMaximized { get; set; }
    public bool CollapseJobs { get; set; } = true;
    /// <summary>Historial de listas de copia (columna de trabajos) visible.</summary>
    public bool ShowJobs { get; set; }
    // Falso: la ventana abre con la lista de archivos visible. La vista
    // compacta queda como opción («Ocultar»), no como estado inicial.
    /// <summary>Modo de ventana al abrir: 0 = reducida, 1 = completa, 2 = automático.</summary>
    /// <summary>0 = solo el progreso (reducida), 1 = completa, 2 = automático. De fábrica
    /// arranca REDUCIDA: es como el usuario quiere ver XoPy al abrirlo.</summary>
    public int WindowMode { get; set; } = 0;
    /// <summary>Arranca con la lista oculta (vista reducida). Encendido de fábrica.</summary>
    public bool CompactView { get; set; } = true;
    public bool ReplaceWindowsCopier { get; set; } = true;
    public bool AskWhenBusy { get; set; } = true;

    /// <summary>
    /// Cuando ya hay una transferencia activa, pregunta si los archivos pegados se añaden
    /// a una lista con trabajo pendiente o se abren en una lista nueva. Se puede desactivar
    /// para que XoPy elija automáticamente; viene activado para no mezclar copias sin avisar.
    /// </summary>
    public bool AskWhenPasting { get; set; } = true;

    /// <summary>
    /// La lista enseña la ruta completa de cada origen («C:\Users\...\foto.jpg») además del
    /// nombre. Viene de FlashCopyPro, donde cada fila muestra la ruta entera.
    /// </summary>
    public bool ShowFullPath { get; set; } = true;

    /// <summary>Lista de archivos a la vista. Se oculta con el botón «Ocultar lista».</summary>
    public bool ShowList { get; set; } = true;

    /// <summary>
    /// ANCHOS DE COLUMNA FIJADOS A MANO. Siete valores (Archivo y ruta, Subcarpeta, Tamaño,
    /// Estado, Progreso, Hash origen, Hash destino); 0 = «que lo reparta XoPy». En cuanto
    /// el usuario arrastra el borde de una columna, ese ancho se guarda aquí y ya no se le
    /// vuelve a tocar, ni al redimensionar la ventana ni al reabrir el programa.
    /// </summary>
    public List<int> ColumnWidths { get; set; } = new();

    /// <summary>
    /// Ancho en píxeles de la columna de listas/trabajos de la izquierda. Se guarda para
    /// que al mostrar u ocultar la lista de copia la ventana vuelva como estaba.
    /// </summary>
    public int ListPanelWidth { get; set; }

    /// <summary>Ancho de la ventana en formato completo, para no estrecharla al volver.</summary>
    public int ExpandedWidth { get; set; }

    /// <summary>
    /// UN SOLO ICONO DE XoPy A LA VISTA. Con la ventana abierta, XoPy ya tiene su botón en
    /// la barra de tareas: enseñar ADEMÁS el icono junto al reloj son dos iconos para un
    /// solo programa, que es justo lo que el usuario no quiere. De fábrica el icono del
    /// área de notificación aparece solo cuando la ventana está escondida. Quien lo quiera
    /// siempre a la vista (para ver el porcentaje junto al reloj) lo marca aquí.
    /// </summary>
    public bool AlwaysShowTrayIcon { get; set; }

    public List<string> Favorites { get; set; } = new();

    // Opciones de copia (todas se aplican de forma conservadora).
    public bool ConfirmDragDrop { get; set; }
    public bool OnlyWhenScrollLockOff { get; set; }
    public bool AlwaysOnTop { get; set; }
    public bool CheckFreeSpace { get; set; } = true;
    public bool UseSystemWriteCache { get; set; } = true;
    public string FastDevices { get; set; } = string.Empty;
    public string SlowDevices { get; set; } = string.Empty;
    public string Language { get; set; } = "es";

}

public sealed class QueueSnapshot
{
    /// <summary>
    /// Versión del FORMATO de la lista guardada. Ausente (0) = listas anteriores a 3.1.9 (se abren por rutas o
    /// con su estado exacto, como antes). 2 = 3.1.9: estado exacto de cada elemento, orden visual, progreso,
    /// errores, verificación, política de conflicto y de error, y reanudación. Una versión MÁS NUEVA que la
    /// de esta aplicación no se abre (no se adivina lo que no conoce).
    /// </summary>
    public const int EsquemaActual = 2;
    public int Esquema { get; set; }

    public string Destination { get; set; } = string.Empty;
    public OperationType Operation { get; set; }
    public List<string> Sources { get; set; } = new();

    /// <summary>
    /// Carpeta propia de cada origen (misma posición que Sources; vacío = la de la lista). Así una
    /// lista guardada conserva el destino de cada elemento. Las listas antiguas no lo traen.
    /// </summary>
    public List<string> SourceDestinations { get; set; } = new();

    /// <summary>Nombre de la lista guardada, para reconocerla al volver a abrirla.</summary>
    public string Name { get; set; } = string.Empty;
    public List<string> ExtraDestinations { get; set; } = new();
    public bool VerifyAfterCopy { get; set; }
    public VerifyAlgorithm Verify { get; set; } = VerifyAlgorithm.Sha256;
    /// <summary>Política de conflicto y de error con la que se guardó (esquema 2). Las listas antiguas: por defecto.</summary>
    public ConflictPolicy Conflict { get; set; } = ConflictPolicy.Ask;
    public ErrorPolicy OnError { get; set; } = ErrorPolicy.Retry;
    /// <summary>Reanudar las copias a medias (esquema 2).</summary>
    public bool ResumePartials { get; set; } = true;
    public DateTime SavedAt { get; set; } = DateTime.Now;

    /// <summary>
    /// REVISIÓN 3.1.2 (5): el ESTADO EXACTO de cada elemento (copiado, sin copiar, carpeta, destino propio).
    /// Lo escriben las listas nuevas; al abrirlas se vuelve a montar tal cual, como «Tal como quedó» del
    /// historial. Las listas antiguas no lo traen y se abren como antes, desde las rutas.
    /// </summary>
    public List<HistoryItem> Elementos { get; set; } = new();
}

public sealed class StartupRequest
{
    public OperationType? Operation { get; set; }
    public List<string> Paths { get; set; } = new();
    /// <summary>Argumentos tal como llegaron al proceso (la instancia elevada los reutiliza para ventanas aparte).</summary>
    public List<string> RawArgs { get; set; } = new();
    public string? Destination { get; set; }

    /// <summary>
    /// Identificador de la PETICIÓN (C-08). Los reintentos del cliente llevan el mismo: el servidor
    /// responde con el resultado ya conocido y no repite la orden (no se copia dos veces por un reintento).
    /// </summary>
    public string? RequestId { get; set; }
    public bool PasteFromClipboard { get; set; }
    public bool StartMinimized { get; set; }
    public bool NoShellHook { get; set; }
    /// <summary>Modo seguro (--safe): sin gancho de teclado ni integración con el Explorador.</summary>
    public bool SafeMode { get; set; }
    public bool AskDestination { get; set; }
    public bool Screenshot { get; set; }
    /// <summary>Ruta del PNG que se genera con --screenshot (solo para las capturas de CI).</summary>
    public string? ScreenshotPath { get; set; }

    /// <summary>
    /// Qué captura pedir: window (por defecto), tabs, menus, options, conflict o history.
    /// Lo usan los flujos de CI para revisar la interfaz en Windows.
    /// </summary>
    public string ScreenshotMode { get; set; } = "window";

    /// <summary>Cerrar al terminar la transferencia pedida por línea de comandos (--exit).</summary>
    public bool ExitWhenDone { get; set; }

    /// <summary>
    /// VENTANA APARTE (--multi). La manda XoPy a XoPy cuando el usuario elige «copiar a la
    /// vez»: esta instancia NO debe hablar con la que ya está abierta (eso metía los
    /// archivos al final de la lista que estaba copiando, que es justo lo contrario de lo
    /// que se pidió), sino abrir su propia ventana con su propia lista y copiar en paralelo.
    /// </summary>
    public bool SeparateWindow { get; set; }

#if XOPY_AUTOPRUEBAS
    /// <summary>Prueba automática de la cola (--self-test-queue); no abre la ventana.</summary>
    public bool SelfTestQueue { get; set; }

    /// <summary>
    /// Prueba de operación mixta (--self-test-mixta): una lista copiando recibe un archivo
    /// CORTADO y debe moverlo mientras lo demás se copia.
    /// </summary>
    public bool SelfTestMixed { get; set; }

    /// <summary>
    /// Prueba de despliegue (--self-test-desplegar): plegar y desplegar una carpeta en una lista
    /// grande debe dejar la lista IGUAL que una reconstrucción completa, y sin congelar la ventana.
    /// </summary>
    public bool SelfTestExpand { get; set; }
    public bool SelfTestContinuacion { get; set; }
    public bool SelfTestGrande { get; set; }

    /// <summary>
    /// Prueba de cola viva (--self-test-cola-viva): con una lista copiando, un archivo que
    /// llega y se pone AL PRINCIPIO debe copiarse en cuanto haya hueco, no al terminar la tanda.
    /// </summary>
    public bool SelfTestQueueOrder { get; set; }

    /// <summary>
    /// Prueba de cancelación (--self-test-cancelar): detiene una copia grande a mitad con cada
    /// motor (nativo, administrado y Robocopy) y comprueba que se detiene sin cerrar XoPy.
    /// </summary>
    public bool SelfTestCancel { get; set; }

    /// <summary>Prueba de repetición: copiar, recopiar y mover dos veces (--self-test-repeat).</summary>
    public bool SelfTestRepeat { get; set; }

    /// <summary>
    /// Prueba de los arreglos de la 2.6.7 (--self-test-arreglos): orden manual al replegar,
    /// anchos de columna, cabecera origen/destino, saltar en pausa, dos copias a la vez en
    /// la misma ventana, ancho de la ventana al mostrar la lista y un solo icono.
    /// </summary>
    public bool SelfTestFixes { get; set; }

    /// <summary>¿Corre alguna autoprueba? Entonces no se abre ningún cuadro que bloquearía la prueba.</summary>
    public bool EnAutopruebas => SelfTestQueue || SelfTestMixed || SelfTestExpand || SelfTestQueueOrder || SelfTestContinuacion || SelfTestGrande
                                 || SelfTestCancel || SelfTestRepeat || SelfTestFixes;
#endif
    public ConflictPolicy? Conflict { get; set; }
    public VerifyAlgorithm? VerifyAlgorithm { get; set; }
    public bool VerifyAfterCopy { get; set; }
    public bool CopyLockedFiles { get; set; }

    /// <summary>
    /// Reanudar copias a medias. ARRANCA EN «SÍ» porque la bandera de la línea de comandos
    /// es «--no-resume»: valía «no» por omisión, así que CADA pegado desde el Explorador
    /// ejecutaba «si no se pidió reanudar, apágalo en los ajustes» y dejaba la casilla
    /// «Reanudar copias parciales» desmarcada para siempre, sin que nadie la tocara.
    /// </summary>
    public bool ResumePartials { get; set; } = true;
    public bool WriteChecksumFile { get; set; }
    public int? SecureDeletePasses { get; set; }
    public List<string> ExtraDestinations { get; set; } = new();
    public CopyEngineKind? Engine { get; set; }

    public static StartupRequest Parse(string[] args)
    {
        var request = new StartupRequest();
        args = Repair(args);
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--copy": request.Operation = OperationType.Copy; break;
                case "--move": request.Operation = OperationType.Move; break;
                case "--delete": request.Operation = OperationType.Delete; break;
                case "--test": request.Operation = OperationType.Test; break;
                case "--paste": request.PasteFromClipboard = true; break;
                case "--no-shell-hook": request.NoShellHook = true; break;
                // Modo seguro: solo la ventana. Ni gancho de teclado, ni integración con el
                // Explorador, ni arranque en bandeja. Es la vía de escape cuando algo de la
                // integración deja el equipo atascado.
                case "--safe":
                case "--modo-seguro":
                    request.SafeMode = true;
                    request.NoShellHook = true;
                    request.StartMinimized = false;
                    break;
                case "--tray": request.StartMinimized = true; break;
                // Ventana aparte para copiar a la vez: ni IPC ni instancia única.
                case "--multi":
                case "--nueva-ventana":
                    request.SeparateWindow = true;
                    break;
                case "--exit": request.ExitWhenDone = true; break;
#if XOPY_AUTOPRUEBAS
                case "--self-test-repeat":
                    request.SelfTestRepeat = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                        request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--self-test-cancelar":
                    request.SelfTestCancel = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                        request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--self-test-mixta":
                    request.SelfTestMixed = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                        request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--self-test-desplegar":
                    request.SelfTestExpand = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                        request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--self-test-grande":
                    request.SelfTestGrande = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                        request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--self-test-continuacion":
                    request.SelfTestContinuacion = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                        request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--self-test-cola-viva":
                    request.SelfTestQueueOrder = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                        request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--self-test-queue":
                    request.SelfTestQueue = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                        request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--self-test-arreglos":
                case "--self-test-fixes":
                    request.SelfTestFixes = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                        request.ScreenshotPath = Normalize(args[++i]);
                    break;
#endif
                case "--ask-destination": request.AskDestination = true; break;
                case "--locked": request.CopyLockedFiles = true; break;
                case "--no-resume": request.ResumePartials = false; break;
                case "--checksums": request.WriteChecksumFile = true; break;
                case "--to2":
                    if (i + 1 < args.Length) request.ExtraDestinations.Add(Normalize(args[++i]));
                    break;
                // --script se retiró: su valor se salta para que no se tome como carpeta, y no hace nada.
                case "--script":
                    if (i + 1 < args.Length) i++;
                    break;
                case "--secure":
                    if (i + 1 < args.Length && int.TryParse(args[++i], out var passes)) request.SecureDeletePasses = passes;
                    break;
                // --replace lo envía el menú contextual del Explorador («Pegar con XoPy») y
                // significa «sustituye al copiador de Windows», NO «sobrescribe sin
                // preguntar». Antes no se reconocía y la acción se ignoraba en silencio: el
                // usuario pulsaba «Pegar con XoPy» y no pasaba nada. Se acepta y se deja el
                // conflicto en «preguntar», que es lo que pide el usuario.
                case "--replace": break;
                case "--overwrite": request.Conflict = ConflictPolicy.Overwrite; break;
                case "--skip": request.Conflict = ConflictPolicy.Skip; break;
                case "--rename": request.Conflict = ConflictPolicy.Rename; break;
                case "--verify": request.VerifyAfterCopy = true; break;
                case "--engine":
                    if (i + 1 < args.Length && Enum.TryParse<CopyEngineKind>(args[++i], true, out var engine))
                        request.Engine = engine;
                    break;
                case "--algo":
                    if (i + 1 < args.Length && Enum.TryParse<VerifyAlgorithm>(args[++i], true, out var algorithm))
                        request.VerifyAlgorithm = algorithm;
                    break;
                // «--screenshot» a secas es la foto de la VENTANA PRINCIPAL (la del README).
                // Estaba pegada al mismo bloque que «--screenshot-advanced», así que la
                // captura de la ventana salía siendo el cuadro de Preferencias: por eso
                // xopy-preview.png, xopy-advanced.png y xopy-verify.png eran la misma imagen.
                case "--screenshot":
                    request.Screenshot = true;
                    request.ScreenshotMode = "window";
                    if (i + 1 < args.Length) request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--screenshot-advanced":
                    request.Screenshot = true;
                    request.ScreenshotMode = "advanced";
                    if (i + 1 < args.Length) request.ScreenshotPath = Normalize(args[++i]);
                    break;
                // Foto de la VISTA REDUCIDA, que es con la que ahora arranca XoPy: así cada
                // compilación enseña exactamente lo que ve el usuario al abrir el programa.
                case "--screenshot-compact":
                    request.Screenshot = true;
                    request.ScreenshotMode = "compact";
                    if (i + 1 < args.Length) request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--screenshot-options":
                case "--screenshot-conflict":
                case "--screenshot-tabs":
                case "--screenshot-menus":
                case "--screenshot-history":
                    // El argumento siguiente es la ruta del PNG: se guarda para escribir ahí
                    // y NO se trata como archivo que copiar.
                    request.Screenshot = true;
                    request.ScreenshotMode = arg switch
                    {
                        "--screenshot-tabs" => "tabs",
                        "--screenshot-menus" => "menus",
                        "--screenshot-options" => "options",
                        "--screenshot-conflict" => "conflict",
                        "--screenshot-history" => "history",
                        _ => "window"
                    };
                    // Solo se consume el argumento siguiente si es la ruta del PNG. Antes se
                    // hacía «i++» también cuando no había ruta y se saltaba el primer archivo.
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal)
                        && (args[i + 1].EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                            || !File.Exists(args[i + 1])))
                        request.ScreenshotPath = Normalize(args[++i]);
                    break;
                case "--to":
                    if (i + 1 < args.Length) request.Destination = Normalize(args[++i]);
                    break;
                // LISTA DE ARCHIVOS EN UN ARCHIVO DE TEXTO (UTF-8, una ruta por línea). La
                // manda la extensión del Explorador al soltar una carpeta con miles de
                // archivos: en la línea de comandos no caben y Windows la cortaría.
                case "--lista":
                case "--list-file":
                    if (i + 1 < args.Length)
                    {
                        var listPath = Normalize(args[++i]);
                        // Solo listas temporales de XoPy o de la extensión: cualquier otra ruta se ignora
                        // y NO se borra (esta línea la ejecuta también la instancia elevada).
                        foreach (var line in ListasTemporales.Leer(listPath))
                        {
                            var entry = Normalize(line);
                            if (entry.Length > 0) request.Paths.Add(entry);
                        }
                        ListasTemporales.Borrar(listPath);
                    }
                    break;
                default:
                    if (arg.StartsWith("--to=", StringComparison.OrdinalIgnoreCase)) request.Destination = Normalize(arg[5..]);
                    else if (arg.StartsWith("--screenshot", StringComparison.OrdinalIgnoreCase)) request.Screenshot = true;
                    else if (!arg.StartsWith("-", StringComparison.Ordinal)) request.Paths.Add(Normalize(arg));
                    break;
            }
        }
        return request;
    }

    private static string Normalize(string value)
    {
        var text = value.Trim();
        if (text.Length > 1 && text.StartsWith('"') && text.EndsWith('"')) text = text[1..^1];
        // «E:» sin barra es «la carpeta actual de E:», no la raíz. Se completa.
        if (text.Length == 2 && text[1] == ':' && char.IsLetter(text[0])) text += "\\";
        return text;
    }

    /// <summary>
    /// RESCATE DE UNA LÍNEA DE COMANDOS MAL ENTRECOMILLADA. Al pegar en la raíz de un disco,
    /// la extensión del Explorador mandaba la carpeta como «"E:\"»: la barra final escapa la
    /// comilla de cierre y Windows entrega TODO lo que viene detrás metido en el mismo
    /// argumento («E:" --lista C:\...\xopXXXX.tmp»). El resultado era el aviso «Carpeta de
    /// destino no válida» con la línea de comandos entera dentro. La extensión ya no lo hace,
    /// pero una versión antigua suya puede seguir instalada en el Explorador hasta que se
    /// reinicie: aquí se deshace el estropicio y la orden funciona igual.
    /// </summary>
    private static string[] Repair(string[] args)
    {
        var repaired = new List<string>(args.Length);
        foreach (var arg in args)
        {
            var cut = arg.IndexOf("\" --", StringComparison.Ordinal);
            if (cut < 0) { repaired.Add(arg); continue; }
            repaired.Add(arg[..cut]);
            repaired.AddRange(Tokenize(arg[(cut + 1)..]));
        }
        return repaired.ToArray();
    }

    /// <summary>Parte una línea de comandos en argumentos, respetando las comillas.</summary>
    private static IEnumerable<string> Tokenize(string line)
    {
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"') { quoted = !quoted; continue; }
            if (!quoted && char.IsWhiteSpace(c))
            {
                if (current.Length > 0) { yield return current.ToString(); current.Clear(); }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) yield return current.ToString();
    }

    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(this);

    public static StartupRequest? FromJson(string json)
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<StartupRequest>(json); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return null; }
    }
}

/// <summary>
/// Arreglos de rutas escritas a mano o pegadas. Una carpeta de destino perfectamente
/// válida se daba por «no válida» solo porque traía comillas de un «Copiar como ruta de
/// acceso» del Explorador, un espacio al final, barras de Linux o un %VARIABLE% sin
/// resolver. Aquí se limpia todo eso ANTES de decidir si la ruta sirve o no.
/// </summary>
public static class PathTools
{
    /// <summary>Caracteres que Windows no admite en un nombre de archivo o carpeta.</summary>
    private static readonly char[] Forbidden = { '<', '>', '"', '|', '?', '*' };

    /// <summary>
    /// Deja la ruta como Windows la quiere, sin cambiar a qué carpeta apunta: quita
    /// comillas y espacios sobrantes, resuelve %VARIABLES%, cambia / por \, junta las
    /// barras repetidas y quita los puntos y espacios del final de cada tramo (Windows
    /// los rechaza con «nombre no válido», error 123).
    /// </summary>
    public static string CleanFolder(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var text = value.Trim();

        // «Copiar como ruta de acceso» del Explorador entrega la ruta ENTRE COMILLAS.
        while (text.Length > 1 && text[0] == '"' && text[^1] == '"') text = text[1..^1].Trim();
        text = text.Trim('\u200b', '\u202a', '\u202c', '\ufeff');

        try { if (text.Contains('%')) text = Environment.ExpandEnvironmentVariables(text); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        text = text.Replace('/', '\\');

        // Barras repetidas en medio (C:\fotos\\2025) fuera; el \\servidor\recurso del
        // principio se respeta.
        var prefix = text.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\" : string.Empty;
        var body = prefix.Length > 0 ? text[2..] : text;
        while (body.Contains(@"\\", StringComparison.Ordinal)) body = body.Replace(@"\\", @"\");

        // Puntos y espacios al final de cada tramo: Windows no los admite.
        var parts = body.Split('\\');
        for (var i = 0; i < parts.Length; i++)
        {
            if (i == 0 && parts[i].EndsWith(':')) continue;   // la letra de unidad se deja igual
            parts[i] = parts[i].TrimEnd(' ', '.');
        }
        body = string.Join('\\', parts);
        text = prefix + body;

        // «D:» a secas es la carpeta actual de esa unidad, no su raíz: se deja explícito.
        if (text.Length == 2 && char.IsLetter(text[0]) && text[1] == ':') text += "\\";
        if (text.Length > 3) text = text.TrimEnd('\\');
        return text;
    }

    /// <summary>
    /// Primer carácter prohibido de la ruta (sin contar los dos puntos de la unidad), o
    /// null si no hay ninguno. Sirve para decir QUÉ sobra en vez de «ruta no válida».
    /// </summary>
    public static char? FirstForbiddenChar(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var start = path.Length > 1 && path[1] == ':' ? 2 : 0;
        for (var i = start; i < path.Length; i++)
        {
            var c = path[i];
            if (c == ':' || Array.IndexOf(Forbidden, c) >= 0) return c;
            if (c < 32) return ' ';
        }
        return null;
    }

}

public static class Format
{
    /// <summary>«1 archivo» / «4 archivos». Se acabaron los «archivo(s)» de la interfaz.</summary>
    public static string Files(int count) => count == 1 ? "1 archivo" : $"{count} archivos";

    /// <summary>Concuerda cualquier palabra: Plural(1, "copiado") → «1 copiado».</summary>
    public static string Plural(int count, string singular, string? plural = null)
        => count == 1 ? $"{count} {singular}" : $"{count} {plural ?? singular + "s"}";

    public static string Bytes(long value)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double size = value;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return unit == 0 ? $"{value} B" : $"{size:0.0} {units[unit]}";
    }

    public static string Speed(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0) return "—";
        return $"{Bytes((long)bytesPerSecond)}/s";
    }

    public static string Duration(TimeSpan span)
    {
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}";
        return $"{span.Minutes:00}:{span.Seconds:00}";
    }

    public static string Algorithm(VerifyAlgorithm algorithm) => algorithm switch
    {
        VerifyAlgorithm.Crc32 => "CRC32",
        VerifyAlgorithm.Md5 => "MD5",
        VerifyAlgorithm.Sha1 => "SHA-1",
        VerifyAlgorithm.Sha256 => "SHA-256",
        VerifyAlgorithm.Sha512 => "SHA-512",
        _ => "Sin verificación"
    };
}

/// <summary>Una lista de copia independiente: sus propios archivos y su propio destino,
/// pero compartiendo la misma ventana y pestaña que el resto de listas activas.</summary>
/// <summary>Cómo se ve una lista de copia en el panel de trabajos.</summary>
public enum ListStage
{
    /// <summary>Preparada, todavía no se ha pulsado Copiar.</summary>
    Preparada = 0,
    /// <summary>Se está copiando ahora mismo.</summary>
    Activa = 1,
    /// <summary>Copia empezada y puesta en pausa.</summary>
    Pausada = 2,
    /// <summary>Esperando a que termine la copia que está en marcha.</summary>
    EnEspera = 3,
    /// <summary>Ya terminó: es una copia antigua.</summary>
    Terminada = 4,
    /// <summary>Terminó, pero con archivos que fallaron.</summary>
    ConErrores = 5,
    /// <summary>
    /// Empezada y parada: ni copiando, ni en pausa, ni terminada. Antes caía en «Pausada»
    /// y la tarjeta ponía «En pausa / a medias», que no era verdad —nadie la había puesto
    /// en pausa— y confundía con las copias realmente pausadas.
    /// </summary>
    AMedias = 6,
    /// <summary>Parada a mano con «Detener»: sigue en Trabajos, apagada, hasta pulsar Reanudar.</summary>
    Detenida = 7
}

/// <summary>Un elemento de una lista en el historial: lo necesario para volver a montarlo igual.</summary>
public sealed class HistoryItem
{
    public Guid Id { get; set; }
    /// <summary>Orden inicial del elemento en su lista (3.1.4). 0 en listas guardadas antes de esta versión.</summary>
    public long Llegada { get; set; }
    public Guid? ParentId { get; set; }
    public int Depth { get; set; }
    public ItemKind Kind { get; set; } = ItemKind.File;
    public string Name { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string DestinationPath { get; set; } = string.Empty;
    public string? DestinationRoot { get; set; }
    public OperationType Operation { get; set; }
    public OperationType? RequestedOperation { get; set; }
    public long SizeBytes { get; set; }
    /// <summary>3.1.5: bytes ya copiados de un archivo a medias (sobreviven a «Devolver» desde el historial). 0 en historiales antiguos.</summary>
    public long TransferredBytes { get; set; }
    public ItemState State { get; set; }
    public string? Error { get; set; }
}

public sealed class TransferList
{
    public Guid Id { get; } = Guid.NewGuid();
    /// <summary>
    /// Qué motivos de carpeta protegida ya confirmó el usuario para esta lista (operación + destino + origen
    /// a borrar). Mientras no cambie, no vuelve a preguntar en las tandas siguientes; si cambia, sí.
    /// </summary>
    public string? ProtectedConfirmedKey { get; set; }
    /// <summary>Reemplazo sin espacio para los dos ya confirmado para esta lista (y estas cifras).</summary>
    public string? ReplaceSpaceConfirmedKey { get; set; }
    public string Name { get; set; } = "Lista de copia";
    public string Destination { get; set; } = string.Empty;
    public List<TransferItem> Items { get; } = new();
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    /// <summary>
    /// EL ORDEN DE ESTA LISTA, que es el orden en el que se copia. Cada lista guarda el
    /// suyo. Antes había UNO SOLO para toda la ventana: al pasar a otra lista y volver,
    /// el orden puesto a mano (o por tamaño) se perdía y el motor acababa copiando en el
    /// orden en que se añadieron los archivos, que es justo lo que el usuario señalaba.
    /// </summary>
    [JsonIgnore]
    public List<Guid> VisualOrder { get; } = new();

    /// <summary>
    /// Orden propio de cada vista que NO es la cola (Finalizados, Errores…). Empieza en el orden natural
    /// de la carpeta y se cambia sin tocar el de la cola ni el de las demás vistas. Es solo de la sesión.
    /// </summary>
    public Dictionary<QueueView, List<Guid>> ViewOrders { get; } = new();

    /// <summary>Esta lista está esperando turno: se copiará al terminar la que va delante.</summary>
    public bool Queued { get; set; }

    /// <summary>Parada a mano con «Detener». No se guarda: al reabrir XoPy la lista vuelve normal.</summary>
    [JsonIgnore]
    public bool Detenida { get; set; }

    /// <summary>
    /// Lista «de relleno»: XoPy la deja preparada para la siguiente copia, pero NO se muestra
    /// en la columna Trabajos mientras esté vacía. En cuanto recibe archivos aparece sola.
    /// </summary>
    [JsonIgnore]
    public bool Placeholder { get; set; }

    /// <summary>Operación con la que se lanzará cuando le llegue el turno.</summary>
    public OperationType QueuedOperation { get; set; } = OperationType.Copy;

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Lista de copia" : Name;

    /// <summary>
    /// Estado de la lista para poder distinguir de un vistazo, en el panel de trabajos, las
    /// copias ACTIVAS de las que están EN PAUSA y de las ANTIGUAS, que es lo que pedía el
    /// usuario. <paramref name="running"/> indica si el motor está trabajando en esta lista.
    /// </summary>
    public ListStage Stage(bool running, bool paused)
    {
        if (running) return paused ? ListStage.Pausada : ListStage.Activa;
        if (Detenida) return ListStage.Detenida;
        if (Queued) return ListStage.EnEspera;
        if (Items.Count == 0) return ListStage.Preparada;
        if (Items.Any(item => item.State == ItemState.Failed)) return ListStage.ConErrores;
        if (Items.All(item => item.State is ItemState.Completed or ItemState.Skipped)) return ListStage.Terminada;
        if (Items.Any(item => item.State is ItemState.Completed or ItemState.Paused)) return ListStage.AMedias;
        return ListStage.Preparada;
    }

    public static string StageText(ListStage stage) => stage switch
    {
        ListStage.Activa => "Copiando ahora",
        ListStage.Pausada => "En pausa",
        ListStage.AMedias => "A medias",
        ListStage.EnEspera => "Esperando turno",
        ListStage.Detenida => "Detenida",
        ListStage.Terminada => "Terminada",
        ListStage.ConErrores => "Terminada con errores",
        _ => "Preparada"
    };

    [JsonIgnore]
    public string Summary
    {
        get
        {
            var pending = Items.Count(item => item.State == ItemState.Pending);
            var running = Items.Count(item => item.State == ItemState.Running || item.State == ItemState.Paused);
            var done = Items.Count(item => item.State == ItemState.Completed);
            var failed = Items.Count(item => item.State == ItemState.Failed);
            return $"{done}/{Items.Count}" + (failed > 0 ? $" · {Format.Plural(failed, "error", "errores")}" : string.Empty)
                + (running > 0 ? $" · {running} en curso" : string.Empty)
                + (pending > 0 ? $" · {Format.Plural(pending, "pendiente")}" : string.Empty);
        }
    }
}
