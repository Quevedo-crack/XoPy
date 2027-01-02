using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace XoPy;

public sealed record ConflictPrompt(string SourcePath, string TargetPath, long SourceSize, long TargetSize, DateTime SourceModified, DateTime TargetModified);

public enum ConflictChoice { Overwrite, Skip, Rename, OverwriteAll, SkipAll, Cancel, RenameAll }

public sealed record ErrorPrompt(string FilePath, string Message, int Attempt);

public enum ErrorChoice { Retry, Skip, SkipAll, Abort }

public sealed class EngineOptions
{
    /// <summary>
    /// 3.1.5: TODOS los elementos de la lista (también los ya copiados, que están en Finalizados). El progreso
    /// inicial se calcula sobre ellos; si es null, sobre los elementos que se pasan a Start.
    /// </summary>
    public IReadOnlyList<TransferItem>? ContextoDelProgreso { get; set; }
    public string Destination { get; set; } = string.Empty;
    public List<string> Destinations { get; set; } = new();
    public bool CopyLockedFiles { get; set; }
    public bool ResumePartials { get; set; } = true;
    public int SecureDeletePasses { get; set; }
    /// <summary>
    /// El usuario ya autorizó (en el aviso de la lista) quitar archivos antiguos para hacer sitio.
    /// Si es false, el motor vuelve a pedir permiso antes del primer borrado de este tipo.
    /// </summary>
    public bool ReplaceSpaceAuthorized { get; set; }
    public ConflictPolicy Conflict { get; set; } = ConflictPolicy.Ask;
    public ErrorPolicy OnError { get; set; } = ErrorPolicy.Retry;
    public VerifyAlgorithm Verify { get; set; } = VerifyAlgorithm.None;
    public bool VerifyAfterCopy { get; set; }
    public bool ComputeHashes { get; set; }
    public CopyEngineKind Engine { get; set; } = CopyEngineKind.Native;
    public int RetryCount { get; set; } = 3;
    public int Parallelism { get; set; } = 2;

    /// <summary>Multihilo encendido al empezar. Apagado, la copia va de uno en uno, pero se puede encender en caliente.</summary>
    public bool MultiThreadOn { get; set; } = true;
    /// <summary>
    /// Multihilo AUTOMÁTICO: XoPy recomienda según los discos y lo aplica (MultiThreadOn no se mira).
    /// Apagado, manda MultiThreadOn: «sí» usa el número de Preferencias en cualquier disco, USB incluido.
    /// </summary>
    public bool MultiThreadAuto { get; set; }
    /// <summary>
    /// El NÚMERO de archivos a la vez lo decide el motor mirando los discos: uno solo
    /// dentro de un disco mecánico y varios entre discos rápidos o distintos. Es lo que
    /// hace que una copia de muchos archivos vaya al máximo que dé el equipo en vez de
    /// quedarse a un tercio de la velocidad del disco.
    /// </summary>
    public int BufferSize { get; set; } = 1024 * 1024;
    /// <summary>
    /// Freno de velocidad. La INTERFAZ NUNCA LO FIJA (0 = máxima velocidad). Solo las autopruebas lo usan
    /// para mantener copias lentas que deben poder pausarse o cancelarse.
    /// </summary>
    public long SpeedLimitBytesPerSecond { get; set; }
    public bool PreserveTimestamps { get; set; } = true;
    public bool UseRecycleBin { get; set; } = true;
}

public static class FileLog
{
    /// <summary>3.1.3 (P3 17): un fallo que antes se tragaba en silencio queda registrado con su contexto.</summary>
    internal static void Anotar(string contexto, Exception error)
    {
        try { Write($"{contexto}: {error.GetType().Name}: {error.Message}"); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private static readonly object Gate = new();
    private static StreamWriter? _writer;
    private static DateTime _lastFlush = DateTime.MinValue;
    private static bool _exitHooked;

    private static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XoPy", "transfer.log");

    /// <summary>
    /// EL REGISTRO SE ESCRIBE CON EL ARCHIVO ABIERTO. Antes cada línea abría el archivo,
    /// consultaba su tamaño, escribía y lo cerraba; como se apunta una línea POR ARCHIVO
    /// COPIADO, copiar una carpeta de tres mil archivos pequeños suponía diez mil
    /// operaciones de disco extra —todas dentro del mismo cerrojo, frenando además las
    /// copias en paralelo—. Ahora se mantiene abierto y se vuelca una vez por segundo.
    /// </summary>
    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                EnsureWriter();
                if (_writer is null) return;
                _writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}");
                if ((DateTime.UtcNow - _lastFlush).TotalMilliseconds > 1000)
                {
                    _writer.Flush();
                    _lastFlush = DateTime.UtcNow;
                }
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Escribe una línea y la vuelca AL MOMENTO. Para los diagnósticos que pueden ser la última señal antes de
    /// un fallo (arrastre, tubería): con Write normal, una línea escrita dentro del mismo segundo que la anterior
    /// se queda en el búfer y no llega al disco si el proceso sigue vivo sin escribir más (3.1.4).
    /// </summary>
    public static void Ahora(string message)
    {
        try
        {
            lock (Gate)
            {
                EnsureWriter();
                if (_writer is null) return;
                _writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}");
                _writer.Flush();
                _lastFlush = DateTime.UtcNow;
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>Vuelca al disco lo que quede en el búfer (antes de leer el registro).</summary>
    public static void Flush()
    {
        lock (Gate)
        {
            try { _writer?.Flush(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            _lastFlush = DateTime.UtcNow;
        }
    }

    private static void EnsureWriter()
    {
        // 8 MB y se guarda la vuelta anterior: con doscientos errores en una copia el
        // registro se llenaba y se borraba justo lo que hacía falta para saber qué pasó.
        if (_writer is not null)
        {
            try
            {
                if (_writer.BaseStream.Length > 8 * 1024 * 1024)
                {
                    _writer.Flush();
                    _writer.Dispose();
                    _writer = null;
                    try { File.Copy(LogPath, LogPath + ".1", true); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    try { File.Delete(LogPath); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                }
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        if (_writer is not null) return;

        var directory = Path.GetDirectoryName(LogPath)!;
        Directory.CreateDirectory(directory);
        var stream = new FileStream(LogPath, FileMode.Append, FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete, 16 * 1024);
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = false };
        if (!_exitHooked)
        {
            _exitHooked = true;
            try { AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
    }

    /// <summary>
    /// Apunta un fallo con TODO lo que hace falta para saber por qué: código de Windows,
    /// rutas, tamaños y atributos del destino. Es lo que permite leer un informe y decir
    /// «esto es un archivo de sistema», en vez de adivinar.
    /// </summary>
    public static void Failure(string operation, string source, string target, Exception ex)
    {
        var code = CopyEngine.Win32CodeOf(ex);
        var attributes = "—";
        try { if (File.Exists(target)) attributes = File.GetAttributes(target).ToString(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        var size = "—";
        try { if (File.Exists(source)) size = new FileInfo(source).Length.ToString(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        Write($"ERROR {operation} win32={code} ({ex.GetType().Name}) «{ex.Message}»"
              + $" | origen={source} ({size} B) | destino={target} | atributos destino={attributes}");
        // Un fallo se guarda al momento: si XoPy se cierra justo después, ese renglón es
        // precisamente el que hace falta.
        Flush();
    }
}

public sealed class SkipRequestedException : Exception
{
    public SkipRequestedException() : base("El usuario saltó este archivo.") { }
}

public sealed class CopyEngine
{
    private CancellationTokenSource? _cts;
    private volatile bool _paused;
    /// <summary>
    /// Cerrojo de la pausa GENERAL. Antes la espera era un sondeo: cada hilo miraba la
    /// bandera, dormía 40 ms y volvía a mirar. Al reanudar se perdían hasta 40 ms por cada
    /// bloque y por cada archivo —con miles de archivos pequeños eso es la diferencia
    /// entre recuperar el ritmo y seguir a paso de tortuga—, y mientras tanto los cuatro
    /// hilos estaban despertándose veinticinco veces por segundo para no hacer nada.
    /// Ahora se duerme sobre un evento y se despierta EN EL ACTO al reanudar.
    /// </summary>
    private readonly ManualResetEventSlim _resumeGate = new(true);
    private volatile TaskCompletionSource<bool> _resumeSignal = CompletedSignal();
    private readonly ConcurrentDictionary<Guid, ManualResetEventSlim> _itemPauseEvents = new();

    private static TaskCompletionSource<bool> CompletedSignal()
    {
        var signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        signal.TrySetResult(true);
        return signal;
    }
    private readonly object _parallelismLock = new();
    private TaskCompletionSource _parallelismChanged = NewSignal();
    private EngineOptions? _activeOptions;
    /// <summary>Carpeta principal con la que arrancó la copia en marcha: la que se escribe en disco.</summary>
    private volatile string _runDestination = string.Empty;
    public string RunDestination => _runDestination;
    private int _parallelism = 1;

    /// <summary>Número pedido en Preferencias (tope). Siempre se conserva aunque la copia empiece apagada.</summary>
    public int Ceiling { get; private set; } = 1;

    /// <summary>Número que decidió XoPy al empezar (solo con «automático»; si no, es el tope).</summary>
    public int AutoLimit { get; private set; } = 1;

    /// <summary>Número que se usa al encender el multihilo: el decidido (automático) o el tope.</summary>
    public int TargetParallelism => AutoOn ? AutoLimit : (MultiOn ? Ceiling : 1);

    /// <summary>¿El número lo decide XoPy (automático)?</summary>
    public bool AutoOn { get; private set; }

    /// <summary>Lo que recomienda XoPy para esta copia (1 = de uno en uno).</summary>
    public int RecommendedThreads { get; private set; } = 1;

    /// <summary>
    /// ¿Multihilo ENCENDIDO ahora mismo? Es la decisión que muestra el rayo: automático (lo que recomienda
    /// XoPy) o manual (lo que eligió el usuario). Se actualiza al empezar y al cambiarlo en caliente.
    /// </summary>
    public bool MultiOn { get; private set; }

    /// <summary>Decisión de encendido: automático = la recomendación; manual = la elección.</summary>
    internal static bool MultiOnFor(bool auto, bool on, int recomendado) => MultiOnFor(auto, on, recomendado, int.MaxValue);

    /// <summary>
    /// 3.1.3 (P2 15): el indicador de multihilo es «encendido» solo si el número EFECTIVO de archivos a la vez es
    /// mayor que uno. Antes, con tope 1 el rayo marcaba multihilo copiando de uno en uno.
    /// </summary>
    internal static bool MultiOnFor(bool auto, bool on, int recomendado, int tope) => ThreadsFor(auto, on, tope, recomendado) > 1;

    /// <summary>
    /// Número de archivos a la vez. SIEMPRE es el de Preferencias (el tope) cuando el multihilo está encendido.
    /// El modo automático solo decide si se enciende (según lo que recomienda el disco): no cambia el número.
    /// Apagado, es uno.
    /// </summary>
    internal static int ThreadsFor(bool auto, bool on, int tope, int recomendado)
    {
        // AUTOMÁTICO: el número que decide el copiador, sin tope ni mínimo de Preferencias.
        if (auto) return Math.Max(1, recomendado);
        // MANUAL ENCENDIDO: exactamente el número configurado. MANUAL APAGADO: un archivo.
        return on ? Math.Max(1, tope) : 1;
    }

    /// <summary>
    /// Límite de seguridad del modo automático para el hardware (no es el máximo de Preferencias).
    /// Evita abrir decenas de archivos a la vez sobre un mismo disco.
    /// </summary>
    internal const int LimiteSeguroAutomatico = 8;

    /// <summary>
    /// Cambia el multihilo EN CALIENTE sin parar la copia: el motor sube o baja sus hilos al número
    /// que corresponda al nuevo modo.
    /// </summary>
    public void ApplyMultiThreadMode(bool auto, bool on)
    {
        var tope = Math.Max(1, Ceiling);
        var n = ThreadsFor(auto, on, tope, RecommendedThreads);
        MultiOn = MultiOnFor(auto, on, RecommendedThreads, tope);
        // 3.2.0: AutoOn es SOLO el modo automático. Antes se fijaba a true también en manual.
        AutoOn = auto;
        AutoLimit = n;
        SetParallelism(n);
    }
    // SALTAR ES «SALTAR ESTE ARCHIVO», NO «SALTAR UNO CUALQUIERA». Antes era una marca
    // suelta: si el archivo terminaba antes de que el motor la mirase, la marca se quedaba
    // puesta y quien la encontraba era el archivo SIGUIENTE, que desaparecía sin que nadie
    // lo hubiera pedido. Ahora se apunta el identificador de cada archivo que se manda
    // saltar y solo ese lo mira.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> _skipIds = new();
    /// <summary>
    /// Archivos que un hilo ya ha cogido y todavía no ha abierto (esperan a la pausa, o a su turno). Siguen en
    /// «En cola», pero son los siguientes que se copiarían: «Saltar» en pausa debe marcar ESTOS primero.
    /// </summary>
    /// <summary>Archivos retenidos que «Reordenar» ha devuelto a la cola: su hilo los suelta sin copiarlos.</summary>
    private readonly ConcurrentDictionary<Guid, byte> _devolver = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, TransferItem> _retenidos = new();
    private List<TransferItem> _current = new();
    /// <summary>
    /// Cerrojo de la cola del motor. Lo comparten el bucle que va sacando archivos y
    /// <see cref="Reorder"/>: reordenar lo que falta por copiar mientras el motor saca el
    /// siguiente archivo sin coordinarse sería la receta para copiar dos veces uno y
    /// saltarse otro.
    /// </summary>
    private readonly object _queueLock = new();
    /// <summary>Cuántos archivos de la cola se han repartido ya (los demás se pueden reordenar).</summary>
    private int _dispatched;
    /// <summary>
    /// ¿Sigue el bucle de reparto aceptando elementos nuevos en su cola? Se cierra DENTRO del
    /// mismo cerrojo en el que el bucle decide que no queda nada: así un elemento añadido
    /// mientras copia entra siempre antes de que el bucle se vaya, o se rechaza y la lista lo
    /// apunta para la tanda siguiente. Nunca se pierde por el medio.
    /// </summary>
    private bool _accepting;
    /// <summary>
    /// Copias de la cola que comparten origen con un corte (Mover). Un corte espera a que terminen
    /// estas copias y, en los destinos que ya escribieron, no vuelve a copiar. Se recalcula al
    /// arrancar y cada vez que entra algo nuevo en la cola.
    /// </summary>
    private Dictionary<string, List<TransferItem>> _siblingCopies = new(StringComparer.OrdinalIgnoreCase);
    private int _running;
    private long _doneBytes;
    private long _totalBytes;
    private int _destinationCount = 1;

    /// <summary>
    /// 3.1.5: progreso inicial de una copia. Cuenta los archivos de TODA la lista que ya están copiados o saltados
    /// (Finalizados) y, de los que van a copiarse, lo que llevan a medias. Se multiplica por los destinos igual
    /// que el resto del motor. Función pura: la comprueban las pruebas.
    /// </summary>
    internal static void CalcularProgresoInicial(IEnumerable<TransferItem> contexto, IEnumerable<TransferItem> aCopiar,
        int destinos, out long total, out long hecho)
    {
        var multiplicador = Math.Max(1, destinos);
        var aCopiarIds = new HashSet<Guid>(aCopiar.Select(item => item.Id));
        long sumaTotal = 0;
        long sumaHecho = 0;
        foreach (var item in contexto)
        {
            if (item.Kind != ItemKind.File) continue;
            var tamano = Math.Max(0, item.SizeBytes);
            if (item.State is ItemState.Completed or ItemState.Skipped)
            {
                sumaTotal += tamano;
                sumaHecho += tamano;
            }
            else if (aCopiarIds.Contains(item.Id))
            {
                sumaTotal += tamano;
                sumaHecho += Math.Clamp(item.TransferredBytes, 0, tamano);
            }
        }
        total = sumaTotal * multiplicador;
        hecho = sumaHecho * multiplicador;
    }
    private long _pausedTicks;
    private long _pauseStarted;
    private long _errors;
    private readonly Stopwatch _clock = new();
    private ConflictChoice? _stickyConflict;
    private ErrorChoice? _stickyError;
    // Un solo cuadro de pregunta a la vez. Con varios archivos en paralelo se abrían tantos
    // cuadros como hilos y «Omitir todos» solo callaba al que estaba delante: los demás
    // seguían preguntando. Ahora las preguntas se hacen en fila y, antes de enseñar la
    // siguiente, se vuelve a mirar si el usuario ya dijo «todos».
    private readonly object _promptGate = new();

    // ---- seguridad de datos ----
    /// <summary>Destinos que una copia de este motor está escribiendo ahora mismo.</summary>
    private readonly ConcurrentDictionary<string, byte> _inFlightTargets = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Candados por destino: dos elementos nunca escriben el mismo archivo a la vez.</summary>
    private readonly SemaphoreSlim[] _targetStripes = CreateStripes(256);

    private static SemaphoreSlim[] CreateStripes(int count)
    {
        var stripes = new SemaphoreSlim[count];
        for (var i = 0; i < count; i++) stripes[i] = new SemaphoreSlim(1, 1);
        return stripes;
    }

    private SemaphoreSlim StripeFor(string target)
    {
        var key = target;
        try { key = Path.GetFullPath(target); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        var hash = StringComparer.OrdinalIgnoreCase.GetHashCode(key) & 0x7FFFFFFF;
        return _targetStripes[hash % _targetStripes.Length];
    }

    /// <summary>
    /// Identidad del ORIGEN de un trozo «.xopy-part»: tamaño y fecha de modificación, guardados en un
    /// archivo oculto «.xopy-part.id» junto al trozo. Así se reanuda entre reinicios, pero solo si el
    /// original no ha cambiado desde que se empezó a copiar.
    /// </summary>
    private static string PartialIdentityPath(string temp) => temp + ".id";

    private static bool PartialBelongsTo(string temp, long sourceLength, long sourceTicks)
    {
        try
        {
            var path = PartialIdentityPath(temp);
            return File.Exists(path) && File.ReadAllText(path).Trim() == sourceLength + "|" + sourceTicks;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static void RecordPartialIdentity(string temp, long sourceLength, long sourceTicks)
    {
        try
        {
            var path = PartialIdentityPath(temp);
            File.WriteAllText(path, sourceLength + "|" + sourceTicks);
            File.SetAttributes(path, FileAttributes.Hidden);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private static void ForgetPartialIdentity(string temp) => TryDeleteFile(PartialIdentityPath(temp));
    private int _waitingForUser;
    // Huella del ORIGEN ya calculada en esta copia. Con dos destinos, cada archivo se leía
    // y se cifraba dos veces para sacar exactamente el mismo número; ahora solo una.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> _sourceHashes = new(StringComparer.OrdinalIgnoreCase);
    // Velocidad reciente (media móvil). La media desde el principio hacía que un parón o
    // una pausa dejasen el número clavado en «lento» durante minutos.
    private long _speedSampleTicks;
    private long _speedSampleBytes;
    private double _recentSpeed;
    /// <summary>
    /// Muestras (instante, bytes copiados) de los últimos treinta segundos. El TIEMPO QUE
    /// QUEDA no se calcula con la velocidad de este instante —que sube y baja con cada
    /// archivo y hacía que el cálculo saltara de «2 min» a «8 s» y luego a «1 h»—, sino con
    /// la media de esta ventana, que es la que de verdad describe cómo va la copia.
    /// </summary>
    private readonly Queue<(long Ticks, long Bytes)> _speedWindow = new();
    /// <summary>Instante (tiempo de copia, sin pausas) en que se movió el primer byte.</summary>
    private long _firstByteTicks;
    private double _etaSeconds;
    private long _etaTicks;
    private long _startedAtUtcTicks;
    private long _finishedAtUtcTicks;

    public event EventHandler? Finished;
    public Func<ConflictPrompt, ConflictChoice>? ConflictResolver { get; set; }

    /// <summary>
    /// Pregunta (antes de quitar un archivo antiguo para hacer sitio) si se autoriza el reemplazo sin espacio.
    /// Recibe los bytes del antiguo y los que faltan. Devuelve true solo si el usuario acepta.
    /// </summary>
    public Func<long, long, bool>? ReplaceSpaceResolver { get; set; }

    private readonly object _replaceSpaceGate = new();
    private bool? _replaceSpaceAnswer;

    /// <summary>Pide (una sola vez por motor) permiso para quitar el antiguo. Sin permiso, nada se borra.</summary>
    private bool AuthorizeReplaceSpace(long antiguo, long falta)
    {
        lock (_replaceSpaceGate)
        {
            if (_replaceSpaceAnswer.HasValue) return _replaceSpaceAnswer.Value;
            var resolver = ReplaceSpaceResolver;
            if (resolver is null)
            {
                _replaceSpaceAnswer = false;
                return false;
            }
            Interlocked.Increment(ref _waitingForUser);
            bool answer;
            try { answer = resolver(antiguo, falta); }
            finally { Interlocked.Decrement(ref _waitingForUser); }
            _replaceSpaceAnswer = answer;
            return answer;
        }
    }

    /// <summary>Huella del origen (tamaño y fecha). Si cambia durante la copia, el original no se borra.</summary>
    private static string SourceStampOf(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length + "|" + info.LastWriteTimeUtc.Ticks : string.Empty;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return string.Empty; }
    }
    public Func<ErrorPrompt, ErrorChoice>? ErrorResolver { get; set; }

    public bool IsRunning => Volatile.Read(ref _running) != 0;
    public bool IsPaused => _paused;

    /// <summary>
    /// Archivos que ESTÁN copiándose en este momento (hilos ocupados). Es la cifra real del rayo:
    /// en pausa o entre archivos vale 0.
    /// </summary>
    public int FilesInFlight
    {
        get
        {
            lock (_queueLock)
            {
                var n = 0;
                foreach (var item in _current)
                    if (item.Kind != ItemKind.Folder && item.State is ItemState.Running or ItemState.Verifying) n++;
                return n;
            }
        }
    }

    /// <summary>
    /// La copia está parada esperando que el usuario conteste a un cuadro (un conflicto o
    /// un error). Sin esto, la ventana enseñaba el mismo archivo congelado, «0 B/s» y
    /// «quedan 00:00», y parecía que XoPy se hubiera colgado.
    /// </summary>
    public bool IsWaitingForUser => Volatile.Read(ref _waitingForUser) > 0;
    public int Parallelism => Volatile.Read(ref _parallelism);

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void SetParallelism(int value)
    {
        value = Math.Clamp(value, 1, 16);
        lock (_parallelismLock)
        {
            if (_parallelism == value) return;
            Volatile.Write(ref _parallelism, value);
            if (_activeOptions is not null) _activeOptions.Parallelism = value;
            var signal = _parallelismChanged;
            _parallelismChanged = NewSignal();
            signal.TrySetResult();
        }
    }

    private (int Limit, Task Changed) ConcurrencySnapshot()
    {
        lock (_parallelismLock) return (_parallelism, _parallelismChanged.Task);
    }

    public void PauseItem(TransferItem item)
    {
        if (!IsRunning || item.Kind != ItemKind.File || item.State is ItemState.Completed or ItemState.Failed or ItemState.Skipped or ItemState.Cancelled) return;
        try { _itemPauseEvents.GetOrAdd(item.Id, _ => new ManualResetEventSlim(true)).Reset(); }
        catch (ObjectDisposedException) { return; }
        item.State = ItemState.Paused;
    }

    public void ResumeItem(TransferItem item)
    {
        try { if (_itemPauseEvents.TryGetValue(item.Id, out var gate)) gate.Set(); }
        catch (ObjectDisposedException errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        if (item.State == ItemState.Paused) item.State = ItemState.Running;
    }

    public bool IsItemPaused(TransferItem item)
    {
        try { return _itemPauseEvents.TryGetValue(item.Id, out var gate) && !gate.IsSet; }
        catch (ObjectDisposedException) { return false; }
    }
    public long TotalBytes => Interlocked.Read(ref _totalBytes);
    public long DoneBytes => Interlocked.Read(ref _doneBytes);
    public long Errors => Interlocked.Read(ref _errors);
    public TimeSpan Elapsed
    {
        get
        {
            var paused = Interlocked.Read(ref _pausedTicks);
            if (_paused)
            {
                var started = Interlocked.Read(ref _pauseStarted);
                if (started > 0) paused += _clock.Elapsed.Ticks - started;
            }
            var elapsed = _clock.Elapsed.Ticks - paused;
            return elapsed > 0 ? TimeSpan.FromTicks(elapsed) : TimeSpan.Zero;
        }
    }

    /// <summary>Tiempo transcurrido desde que comenzó la transferencia, incluyendo el tiempo en pausa.</summary>
    public TimeSpan ElapsedIncludingPauses => _clock.Elapsed;

    /// <summary>
    /// Velocidad de AHORA MISMO, no la media desde que empezó. Se mide por tramos de medio
    /// segundo y se suaviza: así, después de una pausa o de un archivo atascado, el número
    /// vuelve a subir en cuanto la copia corre otra vez (antes arrastraba el parón durante
    /// minutos y parecía que XoPy se hubiera vuelto lento para siempre).
    /// </summary>
    public double SpeedBytesPerSecond
    {
        get
        {
            if (_paused || IsWaitingForUser) return 0;
            var done = DoneBytes;
            lock (_parallelismLock)
            {
                // Reloj SIN las pausas: si se cuenta el rato parado, al reanudar la copia
                // parecía lentísima y el tiempo restante se disparaba a horas.
                var now = Elapsed.Ticks;
                var seconds = (now - _speedSampleTicks) / (double)TimeSpan.TicksPerSecond;
                if (seconds >= 0.5)
                {
                    var bytes = Math.Max(0, done - _speedSampleBytes);
                    var instant = bytes / seconds;
                    _recentSpeed = _recentSpeed <= 0 ? instant : (_recentSpeed * 0.55) + (instant * 0.45);
                    _speedSampleTicks = now;
                    _speedSampleBytes = done;
                    SampleProgressLocked(now, done);
                }
                if (_recentSpeed > 0) return _recentSpeed;
            }
            var elapsed = Elapsed.TotalSeconds;
            return elapsed > 0.4 ? Math.Max(0, done) / elapsed : 0;
        }
    }

    /// <summary>
    /// Guarda una muestra (instante, bytes) para la ventana de velocidad. Lo llaman las dos
    /// medidas, así que la ventana se alimenta aunque la ventana de XoPy no esté pidiendo
    /// la velocidad: antes, si nadie leía «Velocidad», no había muestras y el tiempo
    /// restante se calculaba con la media desde el principio, que incluye el arranque.
    /// </summary>
    private void SampleProgressLocked(long now, long done)
    {
        if (done > 0 && _firstByteTicks <= 0) _firstByteTicks = now;
        if (_speedWindow.Count > 0 && now - _speedWindow.Last().Ticks > 3 * TimeSpan.TicksPerSecond)
            // Hueco largo (ventana minimizada, equipo dormido, disco atascado): la media
            // anterior ya no describe nada y arrastrarla disparaba el tiempo restante.
            _speedWindow.Clear();
        if (_speedWindow.Count > 0 && now <= _speedWindow.Last().Ticks) return;
        _speedWindow.Enqueue((now, done));
        while (_speedWindow.Count > 2
               && (now - _speedWindow.Peek().Ticks) > 12 * TimeSpan.TicksPerSecond)
            _speedWindow.Dequeue();
    }

    /// <summary>
    /// Velocidad con la que se calcula CUÁNTO QUEDA. Son dos medidas y se queda con la
    /// mayor: la de los últimos doce segundos (cómo va AHORA) y la media desde que se
    /// movió el primer byte (cómo ha ido en total, sin contar el rato de preparar la lista
    /// ni las pausas). Antes se usaba una ventana de treinta segundos que, en una copia de
    /// dos minutos, seguía arrastrando el arranque a cero: por eso decía «15 minutos».
    /// </summary>
    public double AverageSpeedBytesPerSecond
    {
        get
        {
            if (_paused) return 0;
            var done = DoneBytes;
            lock (_parallelismLock)
            {
                var now = Elapsed.Ticks;
                SampleProgressLocked(now, done);

                var window = 0d;
                if (_speedWindow.Count >= 2)
                {
                    var first = _speedWindow.Peek();
                    var last = _speedWindow.Last();
                    var seconds = (last.Ticks - first.Ticks) / (double)TimeSpan.TicksPerSecond;
                    var bytes = last.Bytes - first.Bytes;
                    if (seconds >= 0.8 && bytes > 0) window = bytes / seconds;
                }

                var overall = 0d;
                if (_firstByteTicks > 0 && done > 0)
                {
                    var seconds = (now - _firstByteTicks) / (double)TimeSpan.TicksPerSecond;
                    if (seconds >= 0.8) overall = done / seconds;
                }

                var best = Math.Max(window, overall);
                if (best > 0) return best;
            }
            var elapsed = Elapsed.TotalSeconds;
            return elapsed > 0.5 ? Math.Max(0, DoneBytes) / elapsed : 0;
        }
    }

    /// <summary>
    /// TIEMPO QUE QUEDA, DE VERDAD. Tres cosas lo mantienen quieto en vez de dar bandazos:
    ///   1. se calcula con la media de los últimos treinta segundos, no con la velocidad
    ///      de este instante;
    ///   2. el valor que se enseña se acerca poco a poco al calculado (nunca salta), y
    ///      mientras no cambie nada va bajando él solo, como un reloj de cuenta atrás;
    ///   3. durante los dos primeros segundos no se dice nada (TimeSpan.Zero), porque aún
    ///      no hay con qué estimar y era cuando salían las «3 horas» de la nada.
    /// </summary>
    public TimeSpan Remaining
    {
        get
        {
            var left = TotalBytes - DoneBytes;
            if (left <= 0 || !IsRunning) return TimeSpan.Zero;
            // En pausa el número se queda quieto: ni cuenta atrás ni estimación nueva.
            // Y LO MISMO MIENTRAS SE ESPERA UNA RESPUESTA (el cuadro de «¿qué hago con
            // este archivo?»): ahí no se copia nada, la velocidad es 0 B/s y la cuenta
            // atrás seguía corriendo, así que el número bailaba solo y parpadeaba. Si
            // nadie está copiando, el tiempo que queda no cambia.
            if (_paused || IsWaitingForUser)
            {
                lock (_parallelismLock) return TimeSpan.FromSeconds(Math.Clamp(_etaSeconds, 0, 48 * 3600));
            }
            var speed = AverageSpeedBytesPerSecond;
            var elapsed = Elapsed.TotalSeconds;
            if (speed <= 1 || elapsed < 1.5) return TimeSpan.Zero;
            var raw = left / speed;
            lock (_parallelismLock)
            {
                var now = Elapsed.Ticks;
                var step = _etaTicks > 0 ? (now - _etaTicks) / (double)TimeSpan.TicksPerSecond : 0;
                _etaTicks = now;
                if (_etaSeconds <= 0 || step <= 0 || step > 10)
                {
                    _etaSeconds = raw;
                }
                else
                {
                    // Cuenta atrás: lo primero es descontar el tiempo que ha pasado.
                    _etaSeconds = Math.Max(0, _etaSeconds - step);
                    // Y después, acercamiento a la estimación nueva. NO ES SIMÉTRICO a
                    // propósito: bajar es casi inmediato (60 % por segundo) y subir es
                    // lento (12 %). Decir «15 minutos» en una copia de dos es el error que
                    // molesta; quedarse corto un momento, no.
                    var weight = raw < _etaSeconds
                        ? Math.Clamp(step * 0.60, 0, 0.9)
                        : Math.Clamp(step * 0.12, 0, 0.5);
                    _etaSeconds += (raw - _etaSeconds) * weight;
                }
                // Y pase lo que pase, el número que se enseña no se aleja del calculado:
                // como mucho un 40 % por encima. Así no se puede quedar colgado en una
                // cifra enorme mientras la copia vuela.
                _etaSeconds = Math.Clamp(_etaSeconds, raw * 0.5, raw * 1.4);
                if (_etaSeconds < 0.5) _etaSeconds = raw;
                return TimeSpan.FromSeconds(Math.Clamp(_etaSeconds, 0, 48 * 3600));
            }
        }
    }

    /// <summary>Momento (UTC) en que arrancó esta transferencia; DateTime.MinValue si no ha arrancado.</summary>
    public DateTime StartedAtUtc
    {
        get
        {
            var ticks = Interlocked.Read(ref _startedAtUtcTicks);
            return ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : DateTime.MinValue;
        }
    }

    /// <summary>Momento (UTC) en que terminó; DateTime.MinValue si sigue en marcha o no ha arrancado.</summary>
    public DateTime FinishedAtUtc
    {
        get
        {
            var ticks = Interlocked.Read(ref _finishedAtUtcTicks);
            return ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : DateTime.MinValue;
        }
    }

    /// <summary>
    /// Para las pruebas: la PRÓXIMA copia arranca ya en pausa. Sin esto, en un equipo rápido la
    /// copia terminaba antes de que la prueba pudiera pausarla (ocurría dentro del mismo hilo de la ventana).
    /// </summary>
    internal void HoldOnNextStart() => _holdOnStart = true;

    private bool _holdOnStart;

    public bool Start(IEnumerable<TransferItem> items, EngineOptions options)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) return false;
        try
        {
            return StartLocked(items, options);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            // Una excepción antes de lanzar RunAsync dejaría el motor «ocupado» para siempre.
            Volatile.Write(ref _running, 0);
            throw;
        }
    }

    private bool StartLocked(IEnumerable<TransferItem> items, EngineOptions options)
    {
        var hold = _holdOnStart;
        _holdOnStart = false;
        // Una lista puede reintentarse cuando ya se transfirió entera (o después de mover: el
        // origen ya no existe). Antes se volvía a procesar todo y cada archivo acababa en
        // «Error» al 0 %. Se descartan los ya completados y los que no tienen origen.
        var requested = items.ToList();
        var list = new List<TransferItem>(requested.Count);
        var stale = 0;
        foreach (var item in requested)
        {
            // REVISIÓN 3.1.2 (3): lo «Saltado» NO vuelve a copiarse al reanudar (antes sí). Lo completado tampoco.
            if (item.State is ItemState.Completed or ItemState.Skipped) continue;
            // EN ESPERA (3.1.8): sin destino elegido no se copia (ver TransferItem.EsperaDestino).
            if (item.EsperaDestino) continue;
            if (!HasSource(item))
            {
                item.State = ItemState.Failed;
                item.Error = item.Kind == ItemKind.Folder
                    ? "La carpeta de origen ya no existe (puede haberse movido antes)."
                    : "El archivo de origen ya no existe (puede haberse movido antes).";
                item.TransferredBytes = 0;
                stale++;
                continue;
            }
            list.Add(item);
        }
        if (stale > 0)
            FileLog.Write($"Aviso: {stale} elemento(s) sin origen en disco; se marcan como Error sin reintentarlos.");

        if (list.Count == 0)
        {
            Volatile.Write(ref _running, 0);
            return false;
        }

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        _paused = hold;
        if (hold)
        {
            _resumeSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try { _resumeGate.Reset(); } catch (ObjectDisposedException errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        else
        {
            try { _resumeGate.Set(); } catch (ObjectDisposedException errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            _resumeSignal = CompletedSignal();
        }
        Interlocked.Exchange(ref _pausedTicks, 0);
        Interlocked.Exchange(ref _pauseStarted, 0);
        _skipIds.Clear();
        _retenidos.Clear();
        foreach (var item in list) item.CopiedTargets = null;
        lock (_queueLock)
        {
            _current = list;
            _extraParents.Clear();
            _dispatched = 0;
            _accepting = true;
            RebuildSiblingIndexLocked();
        }
        _stickyConflict = null;
        _stickyError = null;
        options.Parallelism = Math.Clamp(options.Parallelism, 1, 16);
        lock (_parallelismLock)
        {
            _activeOptions = options;
            _runDestination = options.Destination ?? string.Empty;
            Volatile.Write(ref _parallelism, options.Parallelism);
            _speedSampleTicks = 0;
            _speedSampleBytes = 0;
            _recentSpeed = 0;
            _speedWindow.Clear();
            _firstByteTicks = 0;
            _etaSeconds = 0;
            _etaTicks = 0;
        }
        Interlocked.Exchange(ref _startedAtUtcTicks, DateTime.UtcNow.Ticks);
        Interlocked.Exchange(ref _finishedAtUtcTicks, 0);
        foreach (var pair in _itemPauseEvents.ToArray())
        {
            pair.Value.Dispose();
            _itemPauseEvents.TryRemove(pair.Key, out _);
        }
        _madeDirectories.Clear();
        options.BufferSize = Math.Clamp(options.BufferSize, 64 * 1024, 8 * 1024 * 1024);
        options.Destinations = DestinationList(options);
        // EL NÚMERO: el tope es el de Preferencias. Con «automático» XoPy lo decide mirando los discos; si no,
        // es el tope. El multihilo puede empezar apagado (una a una) y encenderse en caliente.
        var tope = Math.Max(1, options.Parallelism);
        // La recomendación se calcula siempre (es lo que muestra el botón en automático). Manual: manda el usuario.
        var recomendado = AutoThreads(list, options.Destinations);
        var decidido = ThreadsFor(options.MultiThreadAuto, options.MultiThreadOn, tope, recomendado);
        Ceiling = tope;
        RecommendedThreads = recomendado;
        MultiOn = MultiOnFor(options.MultiThreadAuto, options.MultiThreadOn, recomendado, tope);
        AutoLimit = decidido;
        AutoOn = options.MultiThreadAuto;
        FileLog.Write($"Archivos a la vez: {decidido} (preferencias {tope}, automático={options.MultiThreadAuto}, recomendado {recomendado}, multihilo {(MultiOn ? "encendido" : "apagado")}).");
        options.Parallelism = decidido;
        lock (_parallelismLock) Volatile.Write(ref _parallelism, options.Parallelism);
        if (options.CopyLockedFiles) Privileges.EnableBackupPrivileges();

        var destinations = Math.Max(1, options.Destinations.Count);
        // REVISIÓN 3.1.2 (3): al REANUDAR, lo ya copiado (o saltado) cuenta como hecho desde el principio.
        // Antes el progreso volvía a 0 % aunque la lista estuviera al 60 %.
        // 3.1.5: el progreso inicial cuenta TODA la lista (lo ya copiado en Finalizados y lo que estaba a medias),
        // no solo lo que se pasa a esta ejecución. Antes «Devolver» y reanudar mostraba 0,0 % aunque la lista
        // estuviera copiada en su mayor parte. Lo que cuenta como «a medias» se deshace al empezar ese archivo.
        CalcularProgresoInicial(options.ContextoDelProgreso ?? requested, list, destinations,
            out var totalInicial, out var hechosInicial);
        _destinationCount = destinations;
        Interlocked.Exchange(ref _doneBytes, hechosInicial);
        Interlocked.Exchange(ref _errors, 0);
        Interlocked.Exchange(ref _totalBytes, totalInicial);
        _clock.Restart();
        _sourceHashes.Clear();
        FileLog.Write($"Inicio: {list.Count} elementos, destinos={string.Join(" | ", options.Destinations)}, verificar={options.VerifyAfterCopy} ({options.Verify}), reanudar={options.ResumePartials}");
        _ = Task.Run(() => RunAsync(list, options, _cts.Token));
        return true;
    }

    /// <summary>
    /// Carpetas de los elementos añadidos con la copia en marcha. No entran en la cola, pero hacen
    /// falta para que sus archivos hereden la carpeta de destino propia (RootFor sube por ellas).
    /// </summary>
    private readonly Dictionary<Guid, TransferItem> _extraParents = new();

    /// <summary>
    /// AÑADE ELEMENTOS A LA COLA VIVA. Lo que llega mientras la lista copia entra al final de
    /// la cola del motor, con su operación, y después <see cref="Reorder"/> lo coloca en el
    /// orden visual de la lista: un archivo puesto al principio se copia en cuanto haya hueco,
    /// no al terminar la tanda de ahora. Devuelve false si el motor ya no acepta (terminó,
    /// se canceló o está a punto de acabar): entonces el llamador lo deja para la tanda
    /// siguiente, como antes.
    /// </summary>
    public bool TryAppend(IReadOnlyList<TransferItem> nuevos, OperationType fallback, IReadOnlyList<TransferItem>? padres = null)
    {
        if (!IsRunning) return false;
        int destinations;
        lock (_parallelismLock) destinations = Math.Max(1, _activeOptions?.Destinations.Count ?? 1);
        long bytes = 0;
        lock (_queueLock)
        {
            if (!_accepting) return false;
            var token = _cts?.Token;
            if (token is null || token.Value.IsCancellationRequested) return false;
            var present = new HashSet<Guid>(_current.Select(item => item.Id));
            if (padres is not null)
                foreach (var padre in padres) _extraParents[padre.Id] = padre;
            foreach (var item in nuevos)
            {
                if (item.State == ItemState.Completed) continue;
                if (item.EsperaDestino) continue;   // en espera: sin destino elegido
                if (!present.Add(item.Id)) continue;
                if (!HasSource(item))
                {
                    item.State = ItemState.Failed;
                    item.Error = "El archivo de origen ya no existe (puede haberse movido antes).";
                    continue;
                }
                item.Operation = item.RequestedOperation ?? fallback;
                item.State = ItemState.Pending;
                item.TransferredBytes = 0;
                item.Error = null;
                item.CopiedTargets = null;
                _current.Add(item);
                bytes += Math.Max(0, item.SizeBytes);
            }
            RebuildSiblingIndexLocked();
        }
        if (bytes > 0) Interlocked.Add(ref _totalBytes, bytes * destinations);
        return true;
    }

    /// <summary>Índice id → elemento de la tanda, para subir por las carpetas padre. Se reemplaza entero.</summary>
    private Dictionary<Guid, TransferItem> _byIdIndex = new();

    /// <summary>Carpeta propia del elemento: la suya, la de su carpeta padre o null (= la de la lista).</summary>
    private string? RootFor(TransferItem item)
    {
        var cursor = item;
        for (var guard = 0; cursor is not null && guard < 64; guard++)
        {
            if (!string.IsNullOrWhiteSpace(cursor.DestinationRoot)) return cursor.DestinationRoot;
            if (cursor.ParentId is null) return null;
            cursor = _byIdIndex.TryGetValue(cursor.ParentId.Value, out var padre) ? padre : null;
        }
        return null;
    }

    /// <summary>Destinos de un elemento: su carpeta propia si la tiene; si no, los de la lista.</summary>
    private List<string> DestinationsFor(TransferItem item, EngineOptions options)
    {
        var propia = RootFor(item);
        return string.IsNullOrWhiteSpace(propia) ? DestinationList(options) : new List<string> { propia };
    }

    /// <summary>Recalcula qué copias comparten origen con un corte. Se llama con el cerrojo tomado.</summary>
    private void RebuildSiblingIndexLocked()
    {
        var byId = new Dictionary<Guid, TransferItem>(_current.Count + _extraParents.Count);
        foreach (var item in _current) byId.TryAdd(item.Id, item);
        foreach (var padre in _extraParents.Values) byId.TryAdd(padre.Id, padre);
        _byIdIndex = byId;
        var index = new Dictionary<string, List<TransferItem>>(StringComparer.OrdinalIgnoreCase);
        var moveSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _current)
            if (item.Operation == OperationType.Move && !string.IsNullOrEmpty(item.SourcePath))
                moveSources.Add(item.SourcePath);
        if (moveSources.Count > 0)
        {
            foreach (var item in _current)
            {
                if (item.Operation != OperationType.Copy || string.IsNullOrEmpty(item.SourcePath)
                    || !moveSources.Contains(item.SourcePath)) continue;
                if (!index.TryGetValue(item.SourcePath, out var copies))
                    index[item.SourcePath] = copies = new List<TransferItem>();
                copies.Add(item);
            }
        }
        _siblingCopies = index;
    }

    /// <summary>¿Este corte tiene todavía copias del mismo origen sin terminar? Con el cerrojo tomado.</summary>
    private bool IsWaitingForCopy(TransferItem item)
    {
        if (item.Operation != OperationType.Move || item.SourcePath is null) return false;
        if (!_siblingCopies.TryGetValue(item.SourcePath, out var copies)) return false;
        return copies.Any(copy => !ReferenceEquals(copy, item)
            && (copy.State is ItemState.Pending or ItemState.Running or ItemState.Paused or ItemState.Verifying));
    }

    /// <summary>
    /// El siguiente elemento que se puede ejecutar desde «next». Un corte que aún espera a sus
    /// copias se manda al final de la cola y se sigue con el resto. Devuelve null si todo lo que
    /// queda espera (el llamador aguarda a que termine algo en marcha). Con el cerrojo tomado.
    /// </summary>
    private TransferItem? TakeRunnableLocked(List<TransferItem> items, int next, bool force = false)
    {
        if (next >= items.Count) return null;
        if (force || _siblingCopies.Count == 0) return items[next];
        if (!IsWaitingForCopy(items[next])) return items[next];

        // EL CORTE NO SE MUEVE DE SU SITIO. Antes se mandaba al final de la cola en cada despacho, y
        // subirlo a mano al principio no servía: volvía a caer. Lo que le falta es su copia del mismo
        // archivo: esa copia se adelanta justo delante del corte, y el orden que puso el usuario se conserva.
        var head = items[next];
        if (head.SourcePath is { } origen && _siblingCopies.TryGetValue(origen, out var copias))
        {
            foreach (var copia in copias.ToList())
            {
                if (ReferenceEquals(copia, head) || copia.Operation == OperationType.Move || copia.State != ItemState.Pending) continue;
                for (var k = next + 1; k < items.Count; k++)
                {
                    if (!ReferenceEquals(items[k], copia)) continue;
                    items.RemoveAt(k);
                    items.Insert(next, copia);
                    return copia;
                }
            }
        }

        // Si su copia ya se está haciendo, pasa delante el siguiente que sí se puede copiar.
        // El corte se queda donde estaba, justo detrás.
        for (var k = next + 1; k < items.Count; k++)
        {
            if (IsWaitingForCopy(items[k])) continue;
            var candidato = items[k];
            items.RemoveAt(k);
            items.Insert(next, candidato);
            return candidato;
        }
        return null;
    }

    /// <summary>
    /// Un corte cuyo mismo archivo ya escribió este destino en la tanda: no se vuelve a copiar.
    /// Solo se quita el origen al final, con la misma comprobación de siempre.
    /// </summary>
    private bool AlreadyCopiedBySibling(TransferItem item, string target)
    {
        if (item.Operation != OperationType.Move || item.SourcePath is null) return false;
        if (!_siblingCopies.TryGetValue(item.SourcePath, out var copies)) return false;
        return copies.Any(copy => !ReferenceEquals(copy, item)
            && copy.State == ItemState.Completed
            && copy.CopiedTargets is { } done
            && done.Any(path => string.Equals(path, target, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// RECOLOCA LO QUE FALTA POR COPIAR. El usuario reordena la lista (por tamaño, por
    /// nombre, a mano…) con la copia en marcha o en pausa y el motor tiene que hacerle
    /// caso: lo que ya se está copiando sigue su camino, y TODO lo que aún no ha empezado
    /// pasa a ir en el orden nuevo. Antes el motor se quedaba con la foto del orden que
    /// había al pulsar Copiar y la lista decía una cosa mientras el disco hacía otra.
    /// Devuelve cuántos archivos se han recolocado.
    /// </summary>
    public int Reorder(IReadOnlyList<TransferItem> order)
    {
        if (!IsRunning || order.Count == 0) return 0;
        lock (_queueLock)
        {
            var queue = _current;
            var dispatched = Math.Clamp(_dispatched, 0, queue.Count);

            // RETENIDOS: archivos que un hilo ya cogió pero que esperan a la pausa SIN abrir. Antes se quedaban
            // delante de la cola y reordenar no los movía: la lista y la copia no coincidían. Ahora vuelven a la
            // cola (se recolocan con el resto) y su hilo los suelta sin copiarlos (ver ProcessItemAsync).
            var retenidos = new HashSet<TransferItem>(ReferenceEqualityComparer.Instance);
            foreach (var item in _retenidos.Values.ToList())
            {
                if (item.State != ItemState.Pending) continue;
                if (_retenidos.TryRemove(item.Id, out _))
                {
                    _devolver[item.Id] = 1;
                    retenidos.Add(item);
                }
            }

            // Lo que ya está cogido o empezado (sin los devueltos) se queda en su sitio, delante.
            var head = queue.Take(dispatched).Where(item => !retenidos.Contains(item)).ToList();
            var tail = queue.Skip(dispatched).Concat(retenidos).ToList();
            if (tail.Count <= 1 && retenidos.Count == 0) return 0;

            // Puesto de cada archivo en el orden que pide la lista. Lo que no esté en la
            // lista (se quitó mientras tanto) se va al final sin perder su orden relativo.
            var rank = new Dictionary<Guid, int>(order.Count);
            for (var index = 0; index < order.Count; index++) rank[order[index].Id] = index;
            var sorted = tail
                .OrderBy(item => rank.TryGetValue(item.Id, out var position) ? position : int.MaxValue)
                .ToList();

            var nuevo = head.Concat(sorted).ToList();
            var changed = nuevo.Count != queue.Count;
            for (var index = 0; !changed && index < nuevo.Count; index++)
                if (!ReferenceEquals(nuevo[index], queue[index])) changed = true;
            if (!changed) return 0;

            queue.Clear();
            queue.AddRange(nuevo);
            _dispatched = head.Count;
            FileLog.Write($"Orden nuevo: se recolocan {sorted.Count} archivo(s) pendientes" +
                          (retenidos.Count > 0 ? $" ({retenidos.Count} devuelto(s) de la pausa)." : "."));
            return sorted.Count;
        }
    }

    /// <summary>
    /// El elemento que el motor está copiando ahora mismo, leído de su propia cola. La cabecera
    /// de la ventana lo usa cuando la lista visible no marca ninguno como «en curso»: antes decía
    /// «Preparando la transferencia…» mientras la barra avanzaba.
    /// </summary>
    /// <summary>
    /// El siguiente archivo que el motor copiará, EN SU PROPIO ORDEN (el de la cola ya reordenada): primero el que
    /// un hilo ya tiene cogido y espera a la pausa, luego el primero pendiente que no esté marcado para saltar.
    /// Es la única fuente para la cabecera y para «Saltar», para que coincidan siempre.
    /// </summary>
    public TransferItem? NextPending()
    {
        lock (_queueLock)
        {
            var retenido = _current.FirstOrDefault(item => item.Kind != ItemKind.Folder && item.State == ItemState.Pending
                                                           && _retenidos.ContainsKey(item.Id) && !ShouldSkip(item));
            if (retenido is not null) return retenido;
            var start = Math.Clamp(_dispatched, 0, _current.Count);
            for (var i = start; i < _current.Count; i++)
            {
                var item = _current[i];
                if (item.Kind != ItemKind.Folder && item.State == ItemState.Pending && !ShouldSkip(item)) return item;
            }
            return null;
        }
    }

    public TransferItem? ItemInProgress()
    {
        lock (_queueLock)
        {
            TransferItem? partial = null;
            foreach (var item in _current)
            {
                // Un archivo marcado para saltar ya no es «el que se copia»: la cabecera pasa al siguiente.
                if (item.SaltoPedido) continue;
                if (item.State is ItemState.Running or ItemState.Verifying or ItemState.Paused or ItemState.Measuring)
                    return item;
                if (partial is null && item.TransferredBytes > 0 && item.TransferredBytes < item.SizeBytes
                    && item.State is ItemState.Pending)
                    partial = item;
            }
            return partial;
        }
    }

    /// <summary>
    /// Lo que al motor le queda POR EMPEZAR, en su orden real. Lo usan las autopruebas
    /// para comprobar que reordenar la lista reordena de verdad la copia.
    /// </summary>
    public List<TransferItem> PendingSnapshot()
    {
        lock (_queueLock)
        {
            var queue = _current;
            var start = Math.Clamp(_dispatched, 0, queue.Count);
            return queue.GetRange(start, queue.Count - start);
        }
    }

    public void SetPaused(bool paused)
    {
        if (paused == _paused) return;
        // Quedan anotadas en el registro: el tiempo en pausa NO cuenta en «Fin» y, sin esta
        // línea, un parón de minutos parecía una copia rapidísima (33 s para 12 min de reloj).
        FileLog.Write(paused ? "Pausa de la copia (" + DateTime.Now.ToString("HH:mm:ss") + ")."
                             : "Reanudada la copia (" + DateTime.Now.ToString("HH:mm:ss") + ").");
        if (paused)
        {
            Interlocked.Exchange(ref _pauseStarted, _clock.Elapsed.Ticks);
            _resumeSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try { _resumeGate.Reset(); } catch (ObjectDisposedException errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        else
        {
            // Primero se abre el cerrojo y después se recalculan los tiempos: así los hilos
            // ya están copiando mientras se ajusta la muestra de velocidad.
            try { _resumeGate.Set(); } catch (ObjectDisposedException errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            _resumeSignal.TrySetResult(true);
            var started = Interlocked.Exchange(ref _pauseStarted, 0);
            if (started > 0) Interlocked.Add(ref _pausedTicks, _clock.Elapsed.Ticks - started);
            // REANUDAR ES REANUDAR TODO. Si antes se había pausado algún archivo suelto
            // («Pausar lo seleccionado»), su cerrojo seguía cerrado y el botón Reanudar no
            // lo abría: la copia se quedaba parada para siempre aunque la ventana dijera
            // «Transferencia en curso». El botón grande manda sobre las pausas sueltas.
            foreach (var pair in _itemPauseEvents.ToArray())
            {
                try { pair.Value.Set(); }
                catch (ObjectDisposedException errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            lock (_parallelismLock)
            {
                // Mismo reloj que SpeedBytesPerSecond (Elapsed, SIN las pausas). Antes se usaba
                // _clock.Elapsed (con pausas): tras reanudar, la muestra quedaba en el futuro y la
                // velocidad no se volvía a calcular hasta mucho después.
                _speedSampleTicks = Elapsed.Ticks;
                _speedSampleBytes = DoneBytes;
                _recentSpeed = 0;
            }
        }
        _paused = paused;
    }

    /// <summary>
    /// Omite el archivo que se está copiando en este momento, ESTÉ COMO ESTÉ: copiando,
    /// en pausa general o con ese archivo suelto en pausa. La marca la miran los tres
    /// caminos de copia (nativo, Robocopy y administrado) en su bucle de avance; aquí
    /// además se despierta a los que estén esperando en la pausa para que no haya que
    /// reanudar antes de poder saltar.
    /// </summary>
    /// <summary>Archivo activo: se copia, se verifica, se mide o está en pausa abierto.</summary>
    private static bool EsActivo(TransferItem item) =>
        item.Kind != ItemKind.Folder && item.State is ItemState.Running or ItemState.Paused or ItemState.Verifying or ItemState.Measuring;

    /// <summary>
    /// Omite UN solo archivo por pulsación. Con <paramref name="objetivo"/> (el archivo que la interfaz muestra
    /// como actual) salta ese y solo ese; nunca otro. Sin objetivo, salta el primer activo de la cola o, si no hay
    /// ninguno abierto, el siguiente pendiente. Los demás trabajadores siguen con normalidad.
    /// </summary>
    public bool SkipCurrent(Guid? objetivo = null)
    {
        // 3.2.6: la lista _current la modifican TryAppend y Reorder bajo _queueLock. Leerla sin el bloqueo
        // podía lanzar «Collection was modified».
        lock (_queueLock) return SkipCurrentCore(objetivo);
    }

    private bool SkipCurrentCore(Guid? objetivo)
    {
        if (objetivo is { } id)
        {
            var elegido = _current.FirstOrDefault(item => item.Id == id && item.Kind != ItemKind.Folder);
            if (elegido is null) return false;
            // Mostrado y activo: se salta ESE. Si ya no está activo, NO se salta otro (sería un archivo distinto).
            if (EsActivo(elegido)) return MarcarParaSaltar(elegido);
            if (elegido.State == ItemState.Pending && !ShouldSkip(elegido)) return MarcarPendienteParaSaltar(elegido);
            return false;
        }

        if (!IsRunning) return false;
        var activo = _current.FirstOrDefault(EsActivo);
        if (activo is not null) return MarcarParaSaltar(activo);

        // NADA ABIERTO, PERO LA COPIA SIGUE VIVA (sobre todo en pausa): el siguiente que un hilo ya tiene
        // cogido, y si no, el primero pendiente de la cola.
        var retenido = _current.FirstOrDefault(item => item.Kind != ItemKind.Folder && item.State == ItemState.Pending
                                                       && _retenidos.ContainsKey(item.Id) && !ShouldSkip(item));
        if (retenido is not null) return MarcarPendienteParaSaltar(retenido);
        var pendiente = _current.FirstOrDefault(item => item.Kind != ItemKind.Folder && item.State == ItemState.Pending && !ShouldSkip(item));
        return pendiente is not null && MarcarPendienteParaSaltar(pendiente);
    }

    /// <summary>Marca UN elemento que está abierto o reservado: lo recoge su trabajador en el siguiente paso.</summary>
    private bool MarcarParaSaltar(TransferItem item)
    {
        _skipIds[item.Id] = 1;
        item.SaltoPedido = true;
        return true;
    }

    /// <summary>
    /// Marca UN pendiente que aún no se ha abierto y lo pasa a «Saltado» EN EL ACTO (se ve en la lista). Solo si sigue
    /// pendiente, bajo el cerrojo de la cola: si un hilo ya lo ha empezado, no se toca. Al despacharlo,
    /// ProcessItemAsync consume la marca (TakeSkip) y no lo abre.
    /// </summary>
    private bool MarcarPendienteParaSaltar(TransferItem item)
    {
        lock (_queueLock)
        {
            if (item.State != ItemState.Pending) return false;
            _skipIds[item.Id] = 1;
            item.SaltoPedido = true;
            item.State = ItemState.Skipped;
            item.Error = "Omitido a petición del usuario (Saltar).";
        }
        return true;
    }

    /// <summary>
    /// Saca de la copia en marcha los elementos que el usuario ha quitado de la lista. Un archivo
    /// que aún no se ha abierto ya no se abre; uno que se está copiando se corta. Antes la lista
    /// solo quitaba las filas y el motor seguía copiando su instantánea.
    /// </summary>
    public int ForgetItems(IEnumerable<Guid> ids)
    {
        if (!IsRunning) return 0;
        var marked = 0;
        foreach (var id in ids)
        {
            _skipIds[id] = 1;
            marked++;
        }
        return marked;
    }

    private bool ShouldSkip(TransferItem item) => !_skipIds.IsEmpty && _skipIds.ContainsKey(item.Id);

    private bool TakeSkip(TransferItem item) => _skipIds.TryRemove(item.Id, out _);

    public void Cancel()
    {
        try { _cts?.Cancel(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Archivos a la vez que se usan con el modo automático. Mecánico y mismo disco: uno.
    /// Mecánico con otro disco: dos. Sin mecánicos: el ajuste pedido (sin tope).
    /// </summary>
    private static int AutoThreads(List<TransferItem> list, List<string> destinations)
    {
        try
        {
            var destinos = destinations.Where(d => !string.IsNullOrWhiteSpace(d)).ToList();
            var fuentes = list.Select(item => item.SourcePath).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            // Discos (mecánico, USB, mismo volumen) decide RecomendarHilos, con el límite de seguridad.
            var discos = RecomendarHilos(destinos, fuentes, LimiteSeguroAutomatico,
                ruta => Storage.IsSpinningDisk(ruta),
                ruta => Storage.IsRemovable(ruta) || Storage.IsUsbBus(ruta),
                SameVolume(list, destinations));
            // Características de la lista: con un solo archivo no hay nada que paralelizar, y con archivos
            // muy grandes dos a la vez no mejoran la velocidad y sí aumentan el riesgo sobre el disco.
            var archivos = list.Where(item => item.Kind == ItemKind.File && item.SizeBytes > 0).ToList();
            if (archivos.Count < 2) return 1;
            var mediaBytes = archivos.Average(item => (double)item.SizeBytes);
            return mediaBytes >= 256L * 1024 * 1024 ? Math.Min(discos, 2) : discos;
        }
        // Si la decisión no se puede tomar, se copia de uno en uno: es lo más seguro para los discos.
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return 1; }
    }

    /// <summary>
    /// 3.1.3 (P2 15): decisión del modo automático, pura. Mira TODOS los volúmenes (cada destino y cada origen),
    /// no solo el primero. USB/extraíble en cualquier destino: uno. Mismo volumen: uno si el destino es mecánico;
    /// si no, el pedido. Otros volúmenes con un mecánico o un extraíble (origen o destino): dos. Nunca sube del pedido.
    /// </summary>
    internal static int RecomendarHilos(IReadOnlyList<string> destinos, IReadOnlyList<string> fuentes, int pedido,
        Func<string, bool> giratorio, Func<string, bool> extraible, bool mismoVolumen)
    {
        var pedidoSeguro = Math.Max(1, pedido);
        if (destinos.Any(extraible)) return 1;
        var destinoGiratorio = destinos.Any(giratorio);
        if (mismoVolumen) return destinoGiratorio ? 1 : pedidoSeguro;
        var algunGiratorio = destinoGiratorio || fuentes.Any(giratorio);
        var algunExtraible = fuentes.Any(extraible);
        if (algunGiratorio || algunExtraible) return Math.Min(pedidoSeguro, 2);
        return pedidoSeguro;
    }

    private async Task RunAsync(List<TransferItem> items, EngineOptions options, CancellationToken token)
    {
        try
        {
            var active = new List<Task>();
            var next = 0;
            var idleWaits = 0;
            while (true)
            {
                lock (_queueLock)
                {
                    // «Reordenar» puede haber movido el punto de despacho: se lee el real, no el contador local.
                    next = _dispatched;
                    if (next >= items.Count && active.Count == 0)
                    {
                        _accepting = false;
                        break;
                    }
                }
                // PARADA: lo que aún no había empezado NO pasa a «Cancelado» (eso lo convertía en
                // «Sin copiar» y, al devolver la lista, se perdía que estaba en cola). Sigue
                // Pendiente; solo se espera a lo ya empezado y se sale.
                if (token.IsCancellationRequested && active.Count == 0)
                {
                    lock (_queueLock) _accepting = false;
                    break;
                }

                var snapshot = ConcurrencySnapshot();
                // EN PAUSA NO SE DESPACHA NADA NUEVO. Antes el bucle seguía tomando archivos hasta
                // el límite de hilos y los dejaba esperando dentro de la pausa: quedaban por delante
                // de la cola (marcados como ya empezados) y reordenar la lista no podía moverlos,
                // así que el primero de la lista no era el primero que se copiaba.
                while (next < items.Count && active.Count < snapshot.Limit && !token.IsCancellationRequested && !_paused)
                {
                    // El siguiente archivo se saca CON EL CERROJO: mientras tanto nadie
                    // puede recolocar la cola, así que reordenar la lista durante la copia
                    // no se salta ni repite ningún archivo.
                    TransferItem? item;
                    lock (_queueLock)
                    {
                        // Si no hay nada en marcha y el corte lleva más de 10 s esperando, algo
                        // no terminó como debía: se ejecuta igualmente para no colgar la tanda.
                        next = _dispatched;
                        item = TakeRunnableLocked(items, next, force: active.Count == 0 && idleWaits > 250);
                        if (item is not null)
                        {
                            next++;
                            _dispatched = next;
                            idleWaits = 0;
                        }
                    }
                    // Lo que queda está esperando a sus copias del mismo origen: se espera.
                    if (item is null) break;
                    active.Add(ProcessItemAsync(item, options, token));
                }

                if (active.Count == 0)
                {
                    if (next < items.Count && !token.IsCancellationRequested)
                    {
                        // Parado no es «esperar al corte»: al reanudar no debe forzarse nada.
                        if (_paused) idleWaits = 0; else idleWaits++;
                        await Task.Delay(40).ConfigureAwait(false);
                    }
                    continue;
                }
                if (_paused)
                {
                    // Con la copia parada solo quedan archivos ya empezados (esperando a la
                    // reanudación): se vuelve a mirar cada décima de segundo para retomar el despacho.
                    await Task.WhenAny(active.Append(Task.Delay(100))).ConfigureAwait(false);
                }
                else if (next < items.Count && active.Count >= snapshot.Limit)
                    await Task.WhenAny(active.Append(snapshot.Changed)).ConfigureAwait(false);
                else
                    await Task.WhenAny(active).ConfigureAwait(false);
                active.RemoveAll(task => task.IsCompleted);
            }
        }
        catch (Exception ex)
        {
            FileLog.Write("ERROR general: " + ex);
        }
        finally
        {
            if (token.IsCancellationRequested)
                // Solo lo que estaba A MEDIAS es «cancelado». Lo que no había empezado sigue en cola
                // (Pendiente) para reanudar: nunca pasa a «Sin copiar».
                foreach (var item in items.Where(i => i.State is ItemState.Running or ItemState.Paused or ItemState.Verifying))
                    item.State = ItemState.Cancelled;
            foreach (var pair in _itemPauseEvents.ToArray())
            {
                pair.Value.Dispose();
                _itemPauseEvents.TryRemove(pair.Key, out _);
            }
            // ═══ CUADRAR LA CUENTA AL TERMINAR ═══
            // Cuando la copia acaba ya no queda nada por escribir, así que lo hecho y el
            // total tienen que ser el mismo número: la barra marca el cien por cien y el
            // «tiempo que queda» es cero. Lo que se saltó o falló se va descontando sobre
            // la marcha (DiscardRemaining), pero hay caminos donde ese descuento no puede
            // saber cuántos megas se habían apuntado ya de ese archivo y la cuenta se
            // quedaba corta por unos pocos: la barra se plantaba en el 99 %. Aquí se
            // cuadra de una vez, y SOLO si la copia terminó sola: si la detuvo el
            // usuario, la barra tiene que quedarse donde estaba, que es la verdad.
            if (!token.IsCancellationRequested)
            {
                var hecho = Interlocked.Read(ref _doneBytes);
                if (hecho > 0) Interlocked.Exchange(ref _totalBytes, hecho);
            }
            _clock.Stop();
            lock (_queueLock) _accepting = false;
            Volatile.Write(ref _running, 0);
            Interlocked.Exchange(ref _finishedAtUtcTicks, DateTime.UtcNow.Ticks);
            lock (_parallelismLock) _activeOptions = null;
            if (items.Any(item => item.Operation == OperationType.Move) && Errors == 0)
                CleanupMovedFolders(items);
            // Dos tiempos: el de copia (sin pausas) y el de reloj. Si difieren, hubo pausa o espera.
            FileLog.Write($"Fin: {DoneBytes} bytes en {Elapsed.TotalSeconds:0.0}s de copia, " +
                          $"{ElapsedIncludingPauses.TotalSeconds:0.0}s de reloj (pausas y esperas: " +
                          $"{(ElapsedIncludingPauses - Elapsed).TotalSeconds:0.0}s), errores={Errors}");
            // Al terminar una copia el registro se guarda entero: si luego cierran XoPy a
            // lo bruto (o lo cierra el sistema), el resumen ya está en el disco.
            FileLog.Flush();
            try { Finished?.Invoke(this, EventArgs.Empty); } catch (Exception errorAnotado) { FileLog.Anotar("manejador del evento Finished", errorAnotado); }
        }
    }

    private async Task ProcessItemAsync(TransferItem item, EngineOptions options, CancellationToken token)
    {
        // Hasta que el archivo realmente empieza sigue «En cola»: si se para antes, vuelve a
        // Pendiente y no a Cancelado (Sin copiar). Ver el catch de OperationCanceledException.
        var empezado = false;
        try
        {
            _retenidos[item.Id] = item;
            await WaitWhilePausedAsync(item, token).ConfigureAwait(false);
            // DEVUELTO POR «REORDENAR» MIENTRAS ESPERABA: no se abre. Vuelve a la cola en su nuevo sitio y el
            // despacho lo recoge. La comprobación y la salida de «retenidos» van bajo el mismo cerrojo que Reorder.
            var devuelto = false;
            lock (_queueLock)
            {
                devuelto = _devolver.TryRemove(item.Id, out _);
                if (!devuelto) _retenidos.TryRemove(item.Id, out _);
            }
            if (devuelto)
            {
                item.SaltoPedido = false;
                return;
            }
            // Marcado para saltar ANTES de empezar (se pidió mientras hacía cola): no se
            // abre ni el archivo.
            if (TakeSkip(item)) throw new SkipRequestedException();
            empezado = true;
            _retenidos.TryRemove(item.Id, out _);
            item.State = ItemState.Running;
            item.Error = null;
            // 3.1.5: lo que este archivo aportó al progreso inicial (a medias) se deshace antes de reiniciarlo;
            // al reanudarse, WriteFileAsync lo vuelve a sumar con su tamaño real en disco.
            if (item.TransferredBytes > 0) Interlocked.Add(ref _doneBytes, -item.TransferredBytes * Math.Max(1, _destinationCount));
            item.TransferredBytes = 0;
            item.CurrentFile = null;
            item.HashSource = null;
            item.HashTarget = null;
            await ProcessAsync(item, options, token).ConfigureAwait(false);
            item.SaltoPedido = false;
            if (token.IsCancellationRequested) item.State = ItemState.Cancelled;
            else if (item.State is ItemState.Running or ItemState.Paused or ItemState.Verifying)
            {
                item.State = string.IsNullOrEmpty(item.Error) ? ItemState.Completed : ItemState.Failed;
                if (item.State == ItemState.Completed) item.TransferredBytes = Math.Max(item.TransferredBytes, item.SizeBytes);
            }
        }
        catch (OperationCanceledException) { _retenidos.TryRemove(item.Id, out _); item.State = empezado ? ItemState.Cancelled : ItemState.Pending; }
        catch (SkipRequestedException) { _retenidos.TryRemove(item.Id, out _); item.SaltoPedido = false; item.State = ItemState.Skipped; item.Error ??= "Omitido a petición del usuario (Saltar)."; }
        catch (Exception ex)
        {
            _retenidos.TryRemove(item.Id, out _);
            item.SaltoPedido = false;
            item.State = ItemState.Failed;
            item.Error = Describe(ex, item.SourcePath, item.DestinationPath);
            // Error fuera de la copia en sí (por ejemplo, no se puede crear la carpeta de destino): también
            // cuenta como error y, si la política es «Omitir», lleva el mismo motivo que el resto.
            if (options.OnError == ErrorPolicy.Skip) item.Error = "Omitido tras error: " + item.Error;
            Interlocked.Increment(ref _errors);
            FileLog.Write($"ERROR {item.SourcePath}: {ex}");
        }
        finally
        {
            // Sin marcas huérfanas: el elemento ya no está en la cola de salto, acabe como acabe.
            _skipIds.TryRemove(item.Id, out _);
            item.SaltoPedido = false;
            if (item.State is ItemState.Skipped or ItemState.Failed or ItemState.Cancelled)
                DiscardRemaining(item, Math.Max(1, options.Destinations.Count));
        }
    }

    /// <summary>
    /// LO QUE YA NO SE VA A COPIAR DEJA DE CONTAR. Un archivo saltado, fallido o cancelado
    /// seguía pesando en el total como si estuviera por copiar. Dos destrozos: la barra no
    /// llegaba nunca al cien por cien, y el TIEMPO QUE QUEDA se calculaba con unos megas
    /// que ya nadie iba a escribir, así que se quedaba inflado hasta el final (es lo que
    /// destapó la autoprueba: con tres archivos saltados decía cinco veces más de lo que
    /// faltaba de verdad).
    ///
    /// Se descuenta solo LO QUE FALTABA de ese archivo: si ya se habían copiado unos
    /// cuantos megas antes de rendirse, esos siguen contando como copiados.
    /// </summary>
    private void DiscardRemaining(TransferItem item, int destinations)
    {
        var total = Math.Max(0, item.SizeBytes) * destinations;
        if (total <= 0) return;
        var credited = Math.Clamp(item.TransferredBytes, 0, total);
        var left = total - credited;
        if (left <= 0) return;
        var now = Interlocked.Add(ref _totalBytes, -left);
        // Pase lo que pase, el total nunca queda por debajo de lo ya copiado: el
        // porcentaje no puede pasarse del cien por cien.
        var done = Interlocked.Read(ref _doneBytes);
        if (now < done) Interlocked.Exchange(ref _totalBytes, done);
    }

    /// <summary>
    /// Carpetas de destino que ya se han creado en esta copia. Pedirle a Windows que cree
    /// la misma carpeta diez mil veces (una por archivo) es ir al disco diez mil veces
    /// para nada: con muchos archivos pequeños eso solo ya se notaba.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _madeDirectories =
        new(StringComparer.OrdinalIgnoreCase);

    private void EnsureDirectory(string directory)
    {
        if (_madeDirectories.ContainsKey(directory)) return;
        Directory.CreateDirectory(directory);
        _madeDirectories[directory] = true;
    }

    /// <summary>Indica si el origen del elemento sigue existiendo en disco.</summary>
    private static bool HasSource(TransferItem item)
    {
        var path = item.SourcePath;
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (item.Kind == ItemKind.File) return File.Exists(path);
        // Carpeta o entrada de directorio: basta con que exista la carpeta. Si existe, sus
        // hijos se comprueban uno a uno al copiarse.
        return Directory.Exists(path);
    }

    /// <summary>Tras mover, borra las carpetas de origen que quedaron vacías (incluidas las raíz).</summary>
    /// <summary>Compara byte a byte dos archivos del mismo tamaño.</summary>
    private static bool SameContent(string first, string second)
    {
        try
        {
            using var a = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 128 * 1024);
            using var b = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 128 * 1024);
            // 3.2.6: búferes del pool (antes 2 × 128 KB nuevos en el montón de objetos grandes en cada comparación).
            var bufferA = System.Buffers.ArrayPool<byte>.Shared.Rent(128 * 1024);
            var bufferB = System.Buffers.ArrayPool<byte>.Shared.Rent(128 * 1024);
            try
            {
                while (true)
                {
                    var readA = a.Read(bufferA, 0, 128 * 1024);
                    var readB = b.Read(bufferB, 0, 128 * 1024);
                    if (readA != readB) return false;
                    if (readA == 0) return true;
                    if (!bufferA.AsSpan(0, readA).SequenceEqual(bufferB.AsSpan(0, readB))) return false;
                }
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(bufferA);
                System.Buffers.ArrayPool<byte>.Shared.Return(bufferB);
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            // Si no se puede leer, no se da por buena la copia: el original se queda.
            return false;
        }
    }

    internal static void CleanupMovedFolders(IEnumerable<TransferItem> items)
    {
        // Solo se eliminan carpetas que quedaron VACÍAS: si algo se quedó dentro, no se toca.
        // Antes, con un destino equivocado, la carpeta de origen acababa borrada aunque la
        // copia no se hubiera hecho donde el usuario esperaba.
        foreach (var root in items
                     .Where(item => item.Kind == ItemKind.Folder && item.Operation == OperationType.Move)
                     .Select(item => item.SourcePath)
                     .Where(path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                             .OrderByDescending(path => path.Length))
                {
                    try
                    {
                        if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory, false);
                    }
                    catch (Exception errorAnotado) { FileLog.Anotar("limpieza de carpeta vacía tras mover", errorAnotado); }
                }
                if (!Directory.EnumerateFileSystemEntries(root).Any())
                {
                    Directory.Delete(root, false);
                    FileLog.Write("Carpeta de origen eliminada tras mover: " + root);
                }
            }
            catch (Exception ex)
            {
                FileLog.Write($"No se pudo limpiar la carpeta de origen {root}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// ¿Todo lo que se va a copiar sale y entra en la MISMA unidad? Se mira la letra de
    /// unidad (o el servidor, en rutas de red) del origen y de cada destino.
    /// </summary>
    private static bool SameVolume(List<TransferItem> items, List<string>? destinations)
    {
        try
        {
            if (destinations is null || destinations.Count == 0) return false;
            string? volume = null;
            foreach (var path in destinations)
            {
                var root = Root(path);
                if (root is null) return false;
                if (volume is null) volume = root;
                else if (!string.Equals(volume, root, StringComparison.OrdinalIgnoreCase)) return false;
            }
            foreach (var item in items)
            {
                var root = Root(item.SourcePath);
                if (root is null) return false;
                if (!string.Equals(volume, root, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return volume is not null;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return false;
        }

        static string? Root(string path)
        {
            // 3.1.3 (P2 15): identidad de VOLUMEN real (GUID), no la letra: un punto de montaje o una unión
            // dentro de otra unidad no es el mismo volumen.
            if (string.IsNullOrWhiteSpace(path)) return null;
            var identidad = Storage.IdentidadDeVolumen(path);
            return identidad == "?" ? null : identidad;
        }
    }

    private static List<string> DestinationList(EngineOptions options)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(options.Destination)) list.Add(options.Destination);
        if (options.Destinations is not null) list.AddRange(options.Destinations);
        return list.Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task ProcessAsync(TransferItem item, EngineOptions options, CancellationToken token)
    {
        if (item.Operation == OperationType.Delete)
        {
            await DeleteAsync(item, options, token).ConfigureAwait(false);
            return;
        }

        if (item.Kind == ItemKind.DirectoryEntry)
        {
            var destinations = DestinationsFor(item, options).Where(path => !string.IsNullOrWhiteSpace(path)).ToList();
            if (destinations.Count == 0) throw new IOException("No hay ninguna carpeta de destino.");
            foreach (var destination in destinations)
            {
                var directory = Path.Combine(destination, item.RelativePath);
                DestinoSeguro.Asegurar(destination, directory);
                Directory.CreateDirectory(directory);
            }
            item.TransferredBytes = 0;
            return;
        }

        if (item.Operation == OperationType.Test)
        {
            await TestAsync(item, options, token).ConfigureAwait(false);
            return;
        }

        await TransferFileAsync(item, options, token).ConfigureAwait(false);
    }

    private async Task TransferFileAsync(TransferItem item, EngineOptions options, CancellationToken token)
    {
        var source = Path.GetFullPath(item.SourcePath);
        if (!File.Exists(source)) throw new FileNotFoundException("No se encontró el archivo: " + source, source);
        // Huella del origen ANTES de leerlo: si cambia mientras se copia, la copia no sirve para borrarlo.
        var sourceStamp = SourceStampOf(source);

        var destinations = DestinationsFor(item, options);
        if (destinations.Count == 0 && !string.IsNullOrWhiteSpace(item.DestinationPath))
        {
            var folder = Path.GetDirectoryName(item.DestinationPath);
            if (!string.IsNullOrEmpty(folder)) destinations.Add(folder);
        }
        if (destinations.Count == 0) throw new IOException("No hay ninguna carpeta de destino.");

        var relative = string.IsNullOrWhiteSpace(item.RelativePath) ? Path.GetFileName(source) : item.RelativePath;
        var copied = 0;
        var skipped = 0;
        var failed = 0;
        var successfulTargets = new List<string>(destinations.Count);
        string? firstFailure = null;

        // ---- MOVER DENTRO DEL MISMO DISCO: SE RENOMBRA, NO SE COPIA -------------------
        // Mover 3 GB de D:\ a D:\Películas estaba COPIANDO los 3 GB, verificándolos byte a
        // byte y borrando después el original. Además de tardar una eternidad, cada archivo
        // pasaba por todo el camino de la copia, que es donde salían los cientos de
        // «Acceso denegado». Windows sabe mover un archivo dentro del mismo volumen con un
        // simple renombrado: instantáneo y sin leer ni un byte.
        if (item.Operation == OperationType.Move && destinations.Count == 1 && !_siblingCopies.ContainsKey(source))
        {
            var fastTarget = Path.Combine(destinations[0], relative);
            var fastDirectory = Path.GetDirectoryName(fastTarget);
            if (!string.IsNullOrEmpty(fastDirectory)
                && !SameFilePath(fastTarget, source)
                && SameVolume(source, fastTarget))
            {
                DestinoSeguro.Asegurar(destinations[0], fastDirectory);
                Directory.CreateDirectory(fastDirectory);
                var stripeFast = StripeFor(fastTarget);
                await stripeFast.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var resolvedFast = ResolveTarget(source, fastTarget, options, token);
                    if (resolvedFast is null)
                    {
                        item.State = ItemState.Skipped;
                        item.Error = "Omitido: ya existe en el destino (política «Omitir»).";
                        item.TransferredBytes = item.SizeBytes;
                        Interlocked.Add(ref _doneBytes, Math.Max(0, item.SizeBytes));
                        return;
                    }
                    try
                    {
                        if (TryFastMove(source, resolvedFast, out var avisoAtributos))
                        {
                            item.DestinationPath = resolvedFast;
                            item.TransferredBytes = item.SizeBytes;
                            Interlocked.Add(ref _doneBytes, Math.Max(0, item.SizeBytes));
                            if (item.State is ItemState.Failed) item.State = ItemState.Completed;
                            // «Movido pero no restaurado»: el archivo ESTÁ en el destino; solo fallaron sus atributos.
                            if (avisoAtributos is not null) item.Error = avisoAtributos;
                            FileLog.Write($"Movido en el mismo disco (renombrado): {source} -> {resolvedFast}");
                            return;
                        }
                    }
                    finally { _inFlightTargets.TryRemove(resolvedFast, out _); }
                }
                finally { stripeFast.Release(); }
            }
        }
        // ------------------------------------------------------------------------------

        foreach (var destination in destinations)
        {
            token.ThrowIfCancellationRequested();
            item.State = ItemState.Running;
            item.Error = null;
            var target = Path.Combine(destination, relative);
            // Comprobación AL ESCRIBIR, no solo al empezar: una subcarpeta del destino puede haber sido
            // cambiada por una unión o un enlace después de confirmar la carpeta.
            DestinoSeguro.Asegurar(destination, Path.GetDirectoryName(target) ?? destination);

            // Mover un archivo a su propia ruta no es un conflicto ni una petición de
            // renombrado: se omite sin crear «(1)» y sin marcarlo como error.
            if (item.Operation == OperationType.Move && SameFilePath(source, target))
            {
                skipped++;
                Interlocked.Add(ref _doneBytes, Math.Max(0, item.SizeBytes));
                FileLog.Write($"Mover: origen y destino coinciden; no se cambia {source}");
                continue;
            }

            var directory = Path.GetDirectoryName(target);
            if (string.IsNullOrEmpty(directory)) throw new IOException("Ruta de destino no válida: " + target);
            EnsureDirectory(directory);

            if (AlreadyCopiedBySibling(item, target))
            {
                copied++;
                item.DestinationPath = target;
                successfulTargets.Add(target);
                Interlocked.Add(ref _doneBytes, Math.Max(0, item.SizeBytes));
                FileLog.Write($"Mover: {target} ya lo escribió una copia de esta lista; solo se quita el origen.");
                continue;
            }

            item.TransferredBytes = 0;
            // Un único escritor por destino: dos elementos con el mismo nombre no se pisan ni
            // comparten el mismo trozo temporal. Se toma un solo candado a la vez (sin bloqueos cruzados).
            var stripe = StripeFor(target);
            await stripe.WaitAsync(token).ConfigureAwait(false);
            string resolved = string.Empty;
            try
            {
                resolved = ResolveTarget(source, target, options, token) ?? string.Empty;
                if (resolved.Length == 0)
                {
                    skipped++;
                    Interlocked.Add(ref _doneBytes, Math.Max(0, item.SizeBytes));
                    continue;
                }
                try
                {
                    await CopyWithRetryAsync(source, resolved, item, options, token).ConfigureAwait(false);
                }
                finally { _inFlightTargets.TryRemove(resolved, out _); }
            }
            finally { stripe.Release(); }
            // Un fallo en UN destino no debe impedir escribir en los demás. Se conserva el
            // fallo para no borrar el origen si cualquiera de las copias quedó incompleta.
            if (item.State is ItemState.Failed)
            {
                failed++;
                firstFailure ??= item.Error;
                continue;
            }
            if (item.State is ItemState.Skipped)
            {
                skipped++;
                continue;
            }
            item.DestinationPath = resolved;
            successfulTargets.Add(resolved);
            (item.CopiedTargets ??= new List<string>()).Add(resolved);
            copied++;
        }

        // Nada escrito y nada fallido: no hay copia que confirmar. El origen queda intacto y
        // no es un error (antes un «mover» sin destino escrito salía como «copia no confirmada»).
        if (copied == 0 && failed == 0)
        {
            item.State = ItemState.Skipped;
            item.Error = skipped > 0 ? "Omitido: ya existe en el destino (política «Omitir»)." : "Omitido: no quedó nada que escribir en el destino.";
            item.TransferredBytes = item.SizeBytes;
            return;
        }
        if (failed > 0)
        {
            // No se pierde el origen si faltó cualquiera de los destinos pedidos.
            item.State = ItemState.Failed;
            item.Error = firstFailure ?? "No se completaron todos los destinos de la transferencia.";
            return;
        }

        item.TransferredBytes = item.SizeBytes;
        // No sobrescribir aquí el estado con «Completado»: el resultado de mover se fija
        // después de confirmar una de las rutas que se escribió de verdad.
        if (copied > 0) item.State = ItemState.Running;

        if (item.Operation == OperationType.Move)
        {
            // Si se omitió algún destino (por política de conflicto o porque era el propio
            // origen), conservarlo: otra copia puede haberse escrito, pero borrar el origen
            // dejaría incompleta al menos una de las ubicaciones solicitadas.
            var sourceIsRequestedDestination = destinations.Any(destination =>
                SameFilePath(source, Path.Combine(destination, relative)));
            if (skipped > 0 || sourceIsRequestedDestination)
            {
                var reason = sourceIsRequestedDestination
                    ? "también es uno de los destinos solicitados"
                    : "se omitió al menos un destino";
                FileLog.Write($"Mover: se conserva {source} porque {reason}");
            }
            else
            {
                // Nunca borrar el origen «porque sí». Antes se borraba en cuanto se daba la
                // copia por buena, y con un destino equivocado o vacío eso destruía el original.
                // Ahora solo se borra si un destino escrito existe, tiene el MISMO tamaño y
                // se confirma su contenido.
                try
                {
                    var verifiedDone = false;
                    foreach (var candidate in successfulTargets)
                    {
                        if (!File.Exists(candidate)) continue;
                        var original = new FileInfo(source);
                        var copy = new FileInfo(candidate);
                        if (copy.Length != original.Length) continue;
                        // Doble comprobación: además del tamaño, se comparan los bytes de los
                        // archivos PEQUEÑOS (hasta 16 MB), que acaban de escribirse y siguen en
                        // la memoria de Windows, así que no cuesta casi nada. Con los grandes se
                        // confía en el tamaño: releerlos enteros multiplicaba por tres el
                        // trabajo del disco en cada «mover» y era una de las razones de que la
                        // copia fuera a 25 MB/s. Y si ya se ha verificado por hash, no hay nada
                        // que volver a comparar.
                        var alreadyVerified = options.VerifyAfterCopy && !string.IsNullOrEmpty(item.HashTarget);
                        if (!alreadyVerified && original.Length <= 16L * 1024 * 1024
                            && !SameContent(source, candidate)) continue;
                        // Por encima de 16 MB se compara el HASH del origen con el del destino, leyendo
                        // el contenido real de ambos antes de borrar nada. Solo tamaño ya no basta: un
                        // destino de igual tamaño pero con otros bytes daría por buena una copia rota.
                        if (!alreadyVerified && original.Length > 16L * 1024 * 1024)
                        {
                            var algorithm = options.Verify == VerifyAlgorithm.None ? VerifyAlgorithm.Sha256 : options.Verify;
                            byte[] sourceHash, targetHash;
                            item.State = ItemState.Verifying;
                            try
                            {
                                sourceHash = await Hashing.ComputeAsync(algorithm, source, token).ConfigureAwait(false);
                                targetHash = await Hashing.ComputeAsync(algorithm, candidate, token).ConfigureAwait(false);
                            }
                            finally { item.State = ItemState.Running; }
                            if (!Hashing.Equal(sourceHash, targetHash))
                            {
                                FileLog.Write($"Mover: el hash de {candidate} no coincide con el origen; se conserva {source}");
                                continue;
                            }
                        }
                        // Antes de borrar el original, el destino se vacía a DISCO (no solo a la caché del
                        // sistema): si se corta la luz justo después, el original ya no existe y la copia
                        // tiene que estar entera. Si ese vaciado no se puede confirmar, la copia no cuenta.
                        if (!FlushFileToDisk(candidate))
                        {
                            FileLog.Write($"Mover: no se pudo vaciar {candidate} a disco; se busca otra confirmación");
                            continue;
                        }
                        verifiedDone = true;
                        break;
                    }

                    if (!verifiedDone)
                    {
                        item.Error = "No se borró el original: la copia de destino no se pudo confirmar. " +
                                     "El archivo de origen sigue intacto.";
                        Interlocked.Increment(ref _errors);
                        FileLog.Write($"Mover: no se borra {source} (copia no confirmada en el destino)");
                    }
                    else if (SourceStampOf(source) != sourceStamp)
                    {
                        // El origen cambió mientras se copiaba: la copia puede ser de una versión vieja.
                        item.Error = "No se borró el original: cambió mientras se copiaba. El archivo de origen sigue intacto.";
                        Interlocked.Increment(ref _errors);
                        FileLog.Write($"Mover: no se borra {source} (el origen cambió durante la copia)");
                    }
                    else
                    {
                        DeleteFileForcibly(source);
                    }
                }
                catch (Exception ex)
                {
                    item.Error = "Copiado, pero no se pudo borrar el origen: " + Describe(ex);
                    Interlocked.Increment(ref _errors);
                    FileLog.Write($"No se pudo borrar el origen {source}: {ex}");
                }
            }
        }
    }

    private async Task CopyWithRetryAsync(string source, string target, TransferItem item, EngineOptions options, CancellationToken token)
    {
        var attempt = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await CopyCoreAsync(source, target, item, options, token).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (SkipRequestedException)
            {
                item.State = ItemState.Skipped;
                item.Error = "Omitido a petición del usuario (Saltar).";
                // OJO: NO se le ponen los bytes del archivo entero. Se hacía para que la
                // fila quedara «al 100 %», pero esos megas nunca se escribieron y nadie
                // los había sumado a lo copiado: el descuento de más abajo
                // (DiscardRemaining) veía un archivo «entero» y no descontaba nada, así
                // que el total se quedaba con unos megas fantasma y la barra no llegaba
                // al cien por cien. Un archivo saltado se queda con lo que de verdad se
                // copió de él —normalmente nada— y el resto se descuenta del total.
                FileLog.Write($"Archivo omitido por el usuario: {source}");
                return;
            }
            catch (Exception ex)
            {
                attempt++;
                if (item.TransferredBytes > 0)
                {
                    Interlocked.Add(ref _doneBytes, -item.TransferredBytes);
                    item.TransferredBytes = 0;
                }
                FileLog.Failure($"intento {attempt}", source, target, ex);
                var win32 = Win32ErrorCode(ex);

                // ACCESO DENEGADO (5): casi siempre es el archivo de destino con el atributo
                // de solo lectura, oculto o de sistema, o un trozo de copia anterior
                // («.archivo.xopy-part») que se quedó con esos mismos atributos y que
                // Windows ya no deja sobrescribir. Se limpia todo eso y se prueba UNA vez
                // más. Si vuelve a fallar, esperar no arregla nada.
                if (win32 == 5 && attempt == 1)
                {
                    ClearReadOnly(target);
                    try
                    {
                        var leftover = Path.Combine(Path.GetDirectoryName(target) ?? string.Empty,
                            TempName(Path.GetFileName(target), "xopy-part"));
                        if (File.Exists(leftover))
                        {
                            ClearReadOnly(leftover);
                            TryDeleteFile(leftover);
                        }
                        // El destino que ya existe NO se borra aquí: la copia se escribe aparte y solo
                        // al final reemplaza al anterior. Así un fallo nunca deja el destino sin archivo.
                    }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    continue;
                }

                // Reintentar con espera SOLO cuando tiene sentido: el archivo lo tiene
                // abierto otro programa (32/33) o hay un corte momentáneo de red (64, 1231,
                // 1232). Con «acceso denegado», «no existe» o «ruta no encontrada»,
                // reintentar cuatro veces por archivo era lo que dejaba la segunda copia
                // arrastrándose durante minutos para acabar fallando igual.
                var transient = win32 is 32 or 33 or 64 or 1231 or 1232;
                // Error 112 (disco lleno), 39 (handle disk full) y cuota excedida no se
                // arreglan esperando: no se reintentan automáticamente; se pregunta al usuario.
                var hopeless = IsNonRetryableErrorCode(win32);
                if (transient && attempt <= 2)
                {
                    await Task.Delay(250 * attempt, token).ConfigureAwait(false);
                    continue;
                }
                var choice = DecideError(source, ex, attempt, options, target: target);
                if (choice == ErrorChoice.Retry)
                {
                    if (!hopeless && attempt <= Math.Max(1, options.RetryCount))
                    {
                        await Task.Delay(200 * attempt, token).ConfigureAwait(false);
                        continue;
                    }

                    // Incluso con reintento automático, no abandonar el archivo en silencio:
                    // agotados los reintentos, pedir al usuario la decisión final.
                    choice = DecideError(source, ex, attempt, options, forcePrompt: true, target: target);
                    if (choice == ErrorChoice.Retry)
                    {
                        attempt = 0;
                        continue;
                    }
                }
                if (choice == ErrorChoice.Abort)
                {
                    item.Error = Describe(ex, source, target);
                    _cts?.Cancel();
                    throw;
                }
                item.Error = Describe(ex, source, target);
                if (choice is ErrorChoice.Skip or ErrorChoice.SkipAll)
                {
                    // Omitir TRAS UN ERROR no es un «Omitido» silencioso: cuenta como error y lleva
                    // el motivo. Solo se omite el archivo; el lote sigue.
                    item.Error = "Omitido tras error: " + item.Error;
                    Interlocked.Increment(ref _errors);
                }
                item.State = ItemState.Failed;
                if (choice == ErrorChoice.SkipAll) _stickyError = ErrorChoice.SkipAll;
                return;
            }
        }
    }

    internal static bool IsDiskFullErrorCode(int win32Code) => win32Code is 39 or 112 or 1295;

    internal static bool IsNonRetryableErrorCode(int win32Code)
        => IsDiskFullErrorCode(win32Code) || win32Code is 2 or 3 or 5 or 87 or 123 or 161 or 206;

    private static int Win32ErrorCode(Exception ex) => Win32CodeOf(ex);

    /// <summary>
    /// Código Win32 de una excepción. Solo se extrae si el HRESULT tiene el formato 0x8007xxxx
    /// (FACILITY_WIN32); cualquier otro HRESULT NO se trata como código de Windows (antes se
    /// tomaban sus 16 bits bajos, que pueden significar cualquier cosa).
    /// </summary>
    internal static int Win32CodeOf(Exception ex)
    {
        if (ex is System.ComponentModel.Win32Exception win32) return win32.NativeErrorCode;
        var hr = unchecked((uint)ex.HResult);
        return (hr & 0xFFFF0000u) == 0x80070000u ? (int)(hr & 0xFFFFu) : 0;
    }

    /// <summary>
    /// Errores que NO se arreglan reintentando (no existe, ruta demasiado larga, nombre no válido).
    /// Reintentarlos solo retrasa el aviso.
    /// </summary>
    internal static bool EsErrorPermanente(Exception ex)
        => ex is FileNotFoundException or DirectoryNotFoundException or PathTooLongException
           || Win32CodeOf(ex) is 2 or 3 or 123 or 206;

    /// <summary>
    /// A partir de cuántos bytes merece la pena continuar una copia a medias en vez de
    /// repetirla entera con el motor rápido. Ocho megas es, con cualquier disco actual,
    /// menos de un segundo de copia.
    /// </summary>
    private const long ResumeWorthBytes = 8L * 1024 * 1024;

    /// <summary>
    /// Nombre del temporal junto al destino. El nombre normal («.archivo.xopy-part») se conserva para que
    /// las copias a medias se reanuden como siempre; si el original es tan largo que el temporal pasaría
    /// de 255 caracteres (límite de Windows), se usa un nombre corto derivado del original.
    /// </summary>
    internal static string TempName(string name, string kind)
    {
        if (name.Length <= 200) return "." + name + "." + kind;
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name));
        return "." + Convert.ToHexString(hash, 0, 8).ToLowerInvariant() + "." + kind;
    }

    /// <summary>Fallo de la comprobación de hash o de tamaño tras escribir. El trozo nunca se reanuda.</summary>
    internal sealed class VerificacionFallidaException : IOException
    {
        public VerificacionFallidaException(string message) : base(message) { }
    }

    private async Task CopyCoreAsync(string source, string target, TransferItem item, EngineOptions options, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(target)!;
        var name = Path.GetFileName(target);
        var temp = Path.Combine(directory, TempName(name, "xopy-part"));
        // Temporal para las copias nativa y de Robocopy: el destino anterior NO se toca hasta que
        // la copia nueva está completa y verificada.
        var stage = Path.Combine(directory, TempName(name, "xopy-new"));
        long sourceLength;
        try { sourceLength = new FileInfo(source).Length; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); sourceLength = 0; }
        long sourceTicks;
        try { sourceTicks = new FileInfo(source).LastWriteTimeUtc.Ticks; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); sourceTicks = 0; }

        // SEGUNDA COPIA SOBRE ARCHIVOS QUE YA ESTÁN. Si el destino existe y es de solo
        // lectura, oculto o de sistema, Windows contesta «Acceso denegado (5)» aunque
        // sobren permisos; así es como una carpeta de juego devolvía cientos de errores al
        // copiarla por segunda vez. Antes se limpiaban los atributos DESPUÉS de fallar (y
        // solo en el reintento); ahora se quitan ANTES, que es cuando no cuesta nada.
        if (File.Exists(target))
        {
            try { ClearReadOnly(target); } catch (Exception errorAnotado) { FileLog.Anotar("quitar atributo de solo lectura del destino previo", errorAnotado); }
        }

        long existing = 0;
        if (File.Exists(temp))
        {
            // ATRIBUTOS DEL TROZO ANTERIOR. Windows devuelve «acceso denegado (5)» al
            // volver a crear o ampliar un archivo que está marcado como oculto, de sistema
            // o de solo lectura; un «.archivo.xopy-part» heredado de un intento anterior
            // (o tocado por el antivirus) dejaba el archivo imposible de copiar una y otra
            // vez, que es el error que salía al pausar y reanudar.
            ClearReadOnly(temp);
            // SOLO SE REANUDA UN TROZO QUE ESTE PROCESO ESCRIBIÓ DESDE ESTE MISMO ORIGEN. Antes se
            // continuaba cualquier «.xopy-part»: si el original había cambiado, el resultado era una
            // mezcla de dos contenidos que además pasaba la comprobación de tamaño.
            if (options.ResumePartials && PartialBelongsTo(temp, sourceLength, sourceTicks))
            {
                try { existing = new FileInfo(temp).Length; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); existing = 0; }
            }
            else
            {
                FileLog.Write($"Trozo descartado (sin identidad válida del origen): {temp}");
            }
            // Resto de un intento anterior que NO se va a aprovechar (o que ya no sirve
            // porque es más grande que el origen): se borra ahora. Si se dejaba ahí, la
            // copia terminaba bien pero la carpeta de destino se quedaba con un archivo
            // oculto «.nombre.xopy-part» de propina.
            if (existing == 0 || existing > sourceLength)
            {
                TryDeleteFile(temp);
                existing = 0;
            }
            // APROVECHAR UN TROZO PEQUEÑO SALE CARO. Reanudar obliga a usar la copia
            // administrada: leer y escribir a mano en el temporal y moverlo después, bastante
            // más lento que CopyFileEx, que es lo que usa Windows por dentro. Para unos pocos
            // megas no compensa, y era la razón de que después de pausar y reanudar la copia
            // se quedara arrastrándose: cada archivo con un trozo suelto salía del camino
            // rápido. Por debajo del umbral se tira el trozo y se copia entero, a toda
            // velocidad; por encima (un archivo grande a medias) sí se continúa.
            if (existing > 0 && existing < ResumeWorthBytes && existing != sourceLength
                && options.Engine != CopyEngineKind.Managed)
            {
                FileLog.Write($"Trozo pequeño descartado ({existing} B) en {temp}: sale más rápido copiar el archivo entero.");
                TryDeleteFile(temp);
                existing = 0;
            }
        }

        // NO CABEN LOS DOS. El archivo nuevo se escribe en un temporal y SOLO AL FINAL se coloca encima del
        // antiguo: un instante hacen falta los dos. Si el disco no tiene sitio para el temporal, pero sí lo
        // tendría al quitar el antiguo, se quita el antiguo ANTES (el usuario ya eligió «Reemplazar») y se
        // copia el nuevo. Si ni así cabe, no se toca nada: el antiguo queda intacto y se avisa.
        if (File.Exists(target))
        {
            var libre = FreeBytesFor(directory);
            var falta = sourceLength - existing;
            long antiguo;
            try { antiguo = new FileInfo(target).Length; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); antiguo = 0; }
            if (PuedeQuitarElAntiguo(libre, falta, antiguo))
            {
                // Si el origen no se puede leer, el antiguo NO se toca: el error sale con el archivo intacto.
                try
                {
                    using var sondeo = await OpenSourceReadAsync(source, options, 4096);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new IOException("Sin espacio para tener los dos archivos, y el original no se puede leer: " +
                        "el archivo del destino no se ha tocado. " + ex.Message, ex);
                }
                // Quitar el antiguo solo con permiso explícito (el aviso de la lista, o este cuadro).
                if (!options.ReplaceSpaceAuthorized && !AuthorizeReplaceSpace(antiguo, falta))
                    throw new IOException("Sin espacio para tener los dos archivos: no se autorizó quitar el archivo " +
                        "antiguo. El archivo del destino no se ha tocado.");
                FileLog.Write($"Reemplazo sin espacio para los dos: se quita el antiguo ({antiguo} B) antes de copiar {target}");
                ClearReadOnly(target);
                try { File.Delete(target); }
                catch (Exception ex)
                {
                    // Si el antiguo no se puede quitar, NO se sigue: copiar encima fallaría a mitad y perdería ambos.
                    FileLog.Write("No se pudo quitar el antiguo: " + ex.Message);
                    throw new IOException("No se pudo quitar el archivo antiguo para hacer sitio; el destino no se ha tocado: " +
                        ex.Message, ex);
                }
            }
        }

        // Copia ya terminada en una ejecución anterior: solo hay que verificar y colocar.
        if (existing > 0 && existing == sourceLength)
        {
            try
            {
                item.TransferredBytes = sourceLength;
                Interlocked.Add(ref _doneBytes, sourceLength);
                // Un trozo reanudado se compara SIEMPRE por hash completo (aunque la verificación esté apagada):
                // tamaño y fecha no bastan para saber que el original no cambió por dentro.
                await FinishFileAsync(source, temp, item, options, token, forzarHash: true).ConfigureAwait(false);
                await MoveWithRetryAsync(temp, target);
                ForgetPartialIdentity(temp);
                ApplyMetadata(source, target, options);
                FileLog.Write($"Reanudada (completa) la copia parcial de {target}");
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (SkipRequestedException) { throw; }
            catch (Exception ex)
            {
                // Si el problema es espacio, el trozo sí sirve para reanudar cuando haya
                // sitio: no lo borres ni reinicies la copia.
                if (IsDiskFullErrorCode(Win32ErrorCode(ex))) throw;
                // APROVECHAR EL TROZO ANTERIOR ES UN ATAJO, NO UNA OBLIGACIÓN. Si ese
                // archivo a medias no se puede leer, mover o verificar, se tira y se copia
                // limpio: antes el mismo trozo roto hacía fallar el archivo en cada
                // intento, para siempre.
                FileLog.Write($"No se pudo aprovechar {temp} ({ex.Message}); se copia el archivo entero.");
                TryDeleteFile(temp);
                if (item.TransferredBytes > 0) Interlocked.Add(ref _doneBytes, -item.TransferredBytes);
                existing = 0;
                item.TransferredBytes = 0;
            }
        }

        // Robocopy no tiene un freno que XoPy pueda controlar: con límite de velocidad se usa el motor nativo,
        // que sí lo respeta, y se deja constancia (antes el límite se ignoraba sin avisar).
        if (options.Engine == CopyEngineKind.Robocopy && options.SpeedLimitBytesPerSecond > 0)
            FileLog.Write("Robocopy no admite límite de velocidad: esta copia usa el motor nativo, que sí lo respeta.");

        // Robocopy: el motor más rápido con muchos archivos, redes y rutas largas.
        if (options.Engine == CopyEngineKind.Robocopy && existing == 0 && options.SpeedLimitBytesPerSecond <= 0)
        {
            try
            {
                // Se verifica DENTRO de RobocopyAsync, antes de poner el archivo en el destino: si no
                // coincide, el destino anterior no se ha tocado.
                await RobocopyAsync(source, target, item, options, token,
                    staged => FinishFileAsync(source, staged, item, options, token)).ConfigureAwait(false);
                item.TransferredBytes = item.SizeBytes;
                ApplyMetadata(source, target, options);
                FileLog.Write($"Copia con Robocopy: {source} -> {target}");
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (SkipRequestedException)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (item.TransferredBytes > 0)
                {
                    Interlocked.Add(ref _doneBytes, -item.TransferredBytes);
                    item.TransferredBytes = 0;
                }
                FileLog.Write($"Robocopy falló para {source} ({ex.Message}); se usa el motor nativo.");
            }
        }

        // Motor nativo de Windows (CopyFileEx): mucho más rápido y conserva atributos y fechas.
        // TAMBIÉN CUANDO SE VERIFICA. Antes, pedir verificación (o el archivo de sumas)
        // apagaba este camino y cada archivo se escribía a mano en un «.xopy-part» que
        // después había que renombrar: el triple de trabajo de disco por archivo y, de
        // propina, un temporal oculto en la carpeta de destino, que es justo lo que el
        // antivirus, la protección contra ransomware y OneDrive bloquean con «acceso
        // denegado (error 5)». Ahora se copia rápido y se verifica después, sobre el
        // archivo ya colocado.
        if (options.Engine == CopyEngineKind.Native && existing == 0)
        {
            try
            {
                TryDeleteFile(stage);
                // 3.2.0: medición por fases. La velocidad de copia se mide SOLO con el tiempo de CopyFileExW;
                // la verificación y el movimiento final salen en su propia línea del log.
                var reloj = Stopwatch.StartNew();
                await NativeCopyAsync(source, stage, item, options, token).ConfigureAwait(false);
                var tCopia = reloj.Elapsed;
                item.TransferredBytes = item.SizeBytes;
                reloj.Restart();
                await FinishFileAsync(source, stage, item, options, token).ConfigureAwait(false);
                var tVerif = reloj.Elapsed;
                reloj.Restart();
                await MoveWithRetryAsync(stage, target);
                var tMover = reloj.Elapsed;
                ApplyMetadata(source, target, options);
                var mbCopia = item.SizeBytes / 1048576.0 / Math.Max(0.001, tCopia.TotalSeconds);
                FileLog.Write($"Copia nativa: {source} -> {target}");
                FileLog.Write($"Medición nativa: {item.SizeBytes} B · copia {tCopia.TotalSeconds:F1} s ({mbCopia:F1} MiB/s) · verificación {tVerif.TotalSeconds:F1} s · mover {tMover.TotalSeconds:F1} s");
                return;
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(stage);
                throw;
            }
            catch (SkipRequestedException)
            {
                TryDeleteFile(stage);
                throw;
            }
            catch (Exception ex)
            {
                TryDeleteFile(stage);
                // Disco lleno: el camino administrado no puede arreglarlo y volvería a
                // escribir el mismo archivo antes de preguntar al usuario.
                if (IsDiskFullErrorCode(Win32ErrorCode(ex))) throw;
                if (item.TransferredBytes > 0)
                {
                    Interlocked.Add(ref _doneBytes, -item.TransferredBytes);
                    item.TransferredBytes = 0;
                }
                FileLog.Write($"El motor nativo falló para {source} ({ex.Message}); se usa la copia administrada.");
            }
        }

        RecordPartialIdentity(temp, sourceLength, sourceTicks);
        // Reanudada = el temporal ya tenía bytes de un intento anterior (que pudieron ser de otro contenido).
        var reanudada = existing > 0;
        var keepTemp = false;
        var reiniciar = false;
        try
        {
            if (existing > 0)
            {
                item.TransferredBytes = existing;
                Interlocked.Add(ref _doneBytes, existing);
                FileLog.Write($"Reanudando {temp} desde {existing} de {sourceLength} bytes");
                await WriteFileAsync(source, temp, item, options, token, existing, true).ConfigureAwait(false);
            }
            else
            {
                await WriteFileAsync(source, temp, item, options, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            keepTemp = true;
            throw;
        }
        catch (Exception ex) when ((ex is UnauthorizedAccessException or IOException or NotSupportedException)
                                   && !IsDiskFullErrorCode(Win32ErrorCode(ex)))
        {
            // SI EL TEMPORAL DA PROBLEMAS, SE TIRA Y SE COPIA DIRECTO. Antes, al reanudar
            // un trozo anterior cualquier fallo se daba por definitivo («no mezclamos una
            // copia parcial con una escritura directa»): si ese «.archivo.xopy-part» no se
            // dejaba ampliar —el caso típico es el antivirus o la protección contra
            // ransomware bloqueando el archivo oculto—, el mismo archivo fallaba con
            // «acceso denegado (5)» en CADA intento, una y otra vez. Ahora se descarta el
            // trozo y se copia el archivo entero, que es lo que el usuario quiere.
            TryDeleteFile(temp);
            ForgetPartialIdentity(temp);
            if (item.TransferredBytes > 0) Interlocked.Add(ref _doneBytes, -item.TransferredBytes);
            item.TransferredBytes = 0;
            FileLog.Write($"Temporal no disponible para {target}: {ex.Message}. Se copia por otro temporal.");
            TryDeleteFile(stage);
            try
            {
                await WriteFileAsync(source, stage, item, options, token).ConfigureAwait(false);
                await FinishFileAsync(source, stage, item, options, token).ConfigureAwait(false);
                await MoveWithRetryAsync(stage, target);
                ApplyMetadata(source, target, options);
            }
            finally { TryDeleteFile(stage); }
            return;
        }

        try
        {
            await FinishFileAsync(source, temp, item, options, token, forzarHash: reanudada).ConfigureAwait(false);
            await MoveWithRetryAsync(temp, target);
            ApplyMetadata(source, target, options);
        }
        catch (VerificacionFallidaException) when (reanudada)
        {
            // LA REANUDACIÓN MEZCLABA DOS CONTENIDOS: el original cambió por dentro pero conservó tamaño y
            // fecha, así que el trozo no coincide con él. Se descarta y se copia entera, una sola vez.
            FileLog.Write($"Copia reanudada de {target} no coincide con el origen: se descarta el trozo y se copia entera.");
            reiniciar = true;
        }
        catch (VerificacionFallidaException)
        {
            // Una copia que no coincide con el original NO se reanuda: el trozo se borra (keepTemp
            // sigue en falso) y la siguiente pasada vuelve a copiarla entera y a verificarla.
            FileLog.Write($"Verificación fallida para {target}: se descarta el temporal.");
            throw;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            keepTemp = true;
            throw;
        }
        finally
        {
            if (!keepTemp)
            {
                TryDeleteFile(temp);
                ForgetPartialIdentity(temp);
            }
        }

        if (reiniciar)
        {
            // El temporal ya está borrado y su identidad también: la llamada entra por el camino normal (sin
            // trozo), así que no puede volver a reiniciarse. Los bytes contados para el trozo se deshacen.
            if (item.TransferredBytes > 0) Interlocked.Add(ref _doneBytes, -item.TransferredBytes);
            item.TransferredBytes = 0;
            await CopyCoreAsync(source, target, item, options, token).ConfigureAwait(false);
        }
    }

    private async Task FinishFileAsync(string source, string writtenPath, TransferItem item, EngineOptions options, CancellationToken token, bool forzarHash = false)
    {
        // forzarHash: copias reanudadas. Se comparan por hash completo aunque la verificación esté apagada, y
        // si no coinciden se lanza VerificacionFallidaException (el llamante reinicia la copia).
        var pedida = (options.VerifyAfterCopy || options.ComputeHashes) && options.Verify != VerifyAlgorithm.None;
        if (pedida || forzarHash)
        {
            item.State = ItemState.Verifying;
            try
            {
                var algoritmo = pedida ? options.Verify : VerifyAlgorithm.Sha256;
                byte[] sourceHash;
                if (pedida && !forzarHash && _sourceHashes.TryGetValue(source, out var cacheado))
                {
                    sourceHash = cacheado;
                }
                else
                {
                    sourceHash = await Hashing.ComputeAsync(algoritmo, source, token).ConfigureAwait(false);
                    if (pedida && !forzarHash) _sourceHashes[source] = sourceHash;
                }
                var targetHash = await Hashing.ComputeAsync(algoritmo, writtenPath, token).ConfigureAwait(false);
                if (pedida)
                {
                    item.HashSource = Hashing.ToText(algoritmo, sourceHash);
                    item.HashTarget = Hashing.ToText(algoritmo, targetHash);
                }
                if ((options.VerifyAfterCopy || forzarHash) && !Hashing.Equal(sourceHash, targetHash))
                    throw new VerificacionFallidaException($"{Format.Algorithm(algoritmo)} no coincide al verificar la copia.");
            }
            finally
            {
                item.State = ItemState.Running;
            }
        }

        if (options.PreserveTimestamps)
        {
            try
            {
                var info = new FileInfo(source);
                File.SetLastWriteTimeUtc(writtenPath, info.LastWriteTimeUtc);
                File.SetCreationTimeUtc(writtenPath, info.CreationTimeUtc);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
    }

    private void ApplyMetadata(string source, string target, EngineOptions options)
    {
        try
        {
            // Se conserva también «solo lectura»: antes la copia perdía el atributo sin avisar.
            var attributes = File.GetAttributes(source) & ~(FileAttributes.ReparsePoint | FileAttributes.Directory);
            File.SetAttributes(target, attributes);
        }
        catch (Exception errorAnotado) { FileLog.Anotar("restaurar atributos del destino copiado", errorAnotado); }
    }

    private async Task WriteFileAsync(string source, string destination, TransferItem item, EngineOptions options,
        CancellationToken token, long offset = 0, bool append = false)
    {
        // EL BÚFER SE AJUSTA AL ARCHIVO Y SE ALQUILA, NO SE FABRICA.
        // Con el tamaño de fábrica (4 MiB) cada archivo pedía 4 MiB de memoria nueva para
        // el búfer y otros tantos para cada uno de los dos FileStream: copiar tres mil
        // archivos pequeños significaba pedir y tirar decenas de gigas de memoria, y el
        // recolector de basura paraba la copia una y otra vez. Eso es lo que se veía como
        // «copia un poco, se para, copia un poco» y como una velocidad de bytes por
        // segundo en carpetas con muchos archivos. Ahora el búfer nunca es mayor que el
        // propio archivo, se saca de un almacén común y los FileStream no vuelven a
        // guardar una copia de todo por su cuenta.
        var length = SafeLength(source);
        var wanted = length > 0 ? Math.Min(length - offset, options.BufferSize) : options.BufferSize;
        var size = (int)Math.Clamp(wanted, 64 * 1024, Math.Max(64 * 1024, options.BufferSize));
        // 3.2.6: el FileStream de lectura NO tiene búfer propio (1): el búfer es el de esta copia. Antes el
        // FileStream guardaba otra copia de 4 a 8 MB por archivo (búfer doble).
        await using var input = await OpenSourceReadAsync(source, options, 1);
        if (offset > 0) input.Seek(offset, SeekOrigin.Begin);
        // Atributos del destino ANTES de abrirlo: crear o ampliar un archivo marcado como
        // oculto, de sistema o de solo lectura devuelve «acceso denegado (5)».
        ClearReadOnly(destination);
        // Se deja mirar y borrar mientras se escribe (FileShare.None hacía que el
        // antivirus o el Explorador, al abrir el archivo un instante, provocaran un fallo
        // de uso compartido en mitad de la copia).
        await using var output = new FileStream(destination, append ? FileMode.Append : FileMode.Create, FileAccess.Write,
            FileShare.Read | FileShare.Delete, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);

        // ═══ LEER Y ESCRIBIR A LA VEZ, NO POR TURNOS ═══
        // Aquí estaba la lentitud que el usuario midió en los archivos grandes: «cuatro
        // veces más lento que el copiador de Windows». El bucle hacía
        //
        //      leer 4 MiB → esperar → escribir 4 MiB → esperar → leer 4 MiB → …
        //
        // o sea que mientras leía, el disco de destino estaba parado, y mientras escribía,
        // el de origen. La mitad del tiempo había un disco cruzado de brazos. El copiador
        // de Windows no trabaja así: solapa las dos cosas.
        //
        // Ahora hay DOS búferes que se van turnando: en cuanto un trozo sale hacia el
        // destino, el siguiente ya se está leyendo del origen al otro búfer. Los dos discos
        // trabajan a la vez y, en archivos grandes, el tiempo total se acerca al del más
        // lento de los dos en lugar de ser la suma de ambos.
        // AUDITORÍA 3.1.3 (P2 16): si el SEGUNDO alquiler falla, el primero se devuelve igualmente (antes el fallo
        // ocurría fuera del try y el búfer ya alquilado se perdía). Los alquileres pasan por RentBuffer/ReturnBuffer
        // (costura para las pruebas).
        var bufferA = RentBuffer(size);
        byte[]? bufferB = null;
        // REVISIÓN 3.1.2 (P2-7): declarada FUERA del try para que el finally la vea.
        Task<int>? lecturaEnVuelo = null;
        try
        {
            bufferB = RentBuffer(size);
            var throttle = Stopwatch.StartNew();
            long copied = offset;

            // Tras una pausa se reinicia la cuenta del límite de velocidad: si se medía desde el
            // principio, al reanudar tocaba «esperar» todo el tiempo pausado y avanzaba lentísimo.
            var baseline = offset;
            var paused = false;

            var current = bufferA;
            var spare = bufferB!;
            var read = await input.ReadAsync(current.AsMemory(0, size), token).ConfigureAwait(false);
            // REVISIÓN 3.1.2 (P2-7): la lectura en vuelo se guarda aquí para que el finally la espere
            // ANTES de devolver los búferes al pool. Si no, una cancelación o un fallo entre el inicio de
            // la lectura y su await dejaba una escritura sobre un búfer ya devuelto al pool.

            while (read > 0)
            {
                token.ThrowIfCancellationRequested();
                var pauseNow = _paused || IsItemPaused(item);
                if (paused && !pauseNow)
                {
                    throttle.Restart();
                    baseline = copied;
                }
                paused = pauseNow;
                await WaitWhilePausedAsync(item, token).ConfigureAwait(false);
                if (ShouldSkip(item))
                {
                    TakeSkip(item);
                    throw new SkipRequestedException();
                }

                // Se lanza la escritura de lo que ya está leído y, SIN ESPERARLA, la
                // lectura del trozo siguiente en el otro búfer. Se usan tareas normales
                // (AsTask) y no ValueTask: si una de las dos falla hay que poder esperar a
                // la otra antes de soltar los archivos, y una ValueTask abandonada no se
                // puede volver a mirar.
                // 3.2.1: el freno de velocidad va ANTES de escribir el trozo, no después. Antes el trozo ya estaba
                // escrito cuando el limitador dormía, así que un «Saltar» o una pausa que llegaban en ese rato no
                // evitaban el archivo (quedaba copiado aunque se hubiera pedido saltarlo). Ahora se vuelve a mirar
                // la pausa y la marca de salto justo antes de escribir; no hay lectura en vuelo en este punto.
                await ThrottleAsync(read, throttle, options, token).ConfigureAwait(false);
                await WaitWhilePausedAsync(item, token).ConfigureAwait(false);
                if (ShouldSkip(item))
                {
                    TakeSkip(item);
                    throw new SkipRequestedException();
                }
                var writing = output.WriteAsync(current.AsMemory(0, read), token).AsTask();
                var reading = input.ReadAsync(spare.AsMemory(0, size), token).AsTask();
                lecturaEnVuelo = reading;

                try
                {
                    await writing.ConfigureAwait(false);
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
                    // Que la lectura en vuelo termine antes de cerrar nada: si no, se
                    // cierra el archivo con una operación a medias encima.
                    try { await reading.ConfigureAwait(false); } catch (Exception errorLectura) { Ignorados.Registrar(errorLectura); }
                    throw;
                }

                copied += read;
                item.TransferredBytes = copied;
                item.CurrentFile = source;
                Interlocked.Add(ref _doneBytes, read);

                read = await reading.ConfigureAwait(false);
                lecturaEnVuelo = null;
                (current, spare) = (spare, current);
            }

            await output.FlushAsync(token).ConfigureAwait(false);
        }
        finally
        {
            // Nada de devolver búferes con una lectura todavía escribiendo en ellos.
            if (lecturaEnVuelo is not null)
            {
                try { await lecturaEnVuelo.ConfigureAwait(false); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            ReturnBuffer(bufferA);
            if (bufferB is not null) ReturnBuffer(bufferB);
        }
    }

    /// <summary>
    /// Alquiler de búferes de copia. Costura para las pruebas: permite contar alquileres y devoluciones y forzar el
    /// fallo del segundo alquiler. En producción es el almacén compartido de ArrayPool.
    /// </summary>
    internal static Func<int, byte[]> RentBuffer { get; set; } = n => System.Buffers.ArrayPool<byte>.Shared.Rent(n);

    internal static Action<byte[]> ReturnBuffer { get; set; } = b => System.Buffers.ArrayPool<byte>.Shared.Return(b);

    /// <summary>Abre el origen permitiendo que otro programa lo tenga abierto; si está bloqueado, usa la API de copia de seguridad.</summary>
    /// <summary>Copia un archivo con Robocopy (rápido con muchos archivos, redes y rutas largas).</summary>
    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr processHandle);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(IntPtr processHandle);

    private async Task RobocopyAsync(string source, string target, TransferItem item, EngineOptions options, CancellationToken token,
        Func<string, Task>? verificar = null)
    {
        var targetDirectoryName = Path.GetDirectoryName(target);
        if (string.IsNullOrEmpty(targetDirectoryName)) throw new IOException("Ruta no válida para Robocopy.");
        // Robocopy escribe en una carpeta propia y el archivo se coloca en el destino al final con un
        // renombrado. Una cancelación o un fallo nunca tocan lo que ya había en el destino.
        var stageDirectory = Path.Combine(targetDirectoryName, ".xopy-rc-" + Guid.NewGuid().ToString("N")[..8]);
        var stagedFile = Path.Combine(stageDirectory, Path.GetFileName(target));
        try
        {
            await RobocopyIntoAsync(source, stagedFile, item, options, token).ConfigureAwait(false);
            if (verificar is not null) await verificar(stagedFile).ConfigureAwait(false);
            await MoveWithRetryAsync(stagedFile, target);
        }
        finally
        {
            try { if (Directory.Exists(stageDirectory)) Directory.Delete(stageDirectory, true); } catch (Exception errorAnotado) { FileLog.Anotar("borrar carpeta de preparación", errorAnotado); }
        }
    }

    private async Task RobocopyIntoAsync(string source, string target, TransferItem item, EngineOptions options, CancellationToken token)
    {
        var sourceDirectory = Path.GetDirectoryName(source);
        var targetDirectory = Path.GetDirectoryName(target);
        if (string.IsNullOrEmpty(sourceDirectory) || string.IsNullOrEmpty(targetDirectory))
            throw new IOException("Ruta no válida para Robocopy.");
        var sourceName = Path.GetFileName(source);
        if (!string.Equals(sourceName, Path.GetFileName(target), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Robocopy no puede cambiar el nombre del archivo; se usa otro motor.");

        Directory.CreateDirectory(targetDirectory);
        ClearReadOnly(target);
        var length = new FileInfo(source).Length;

        // Los argumentos van como lista: ArgumentList escapa bien las barras finales (una ruta
        // «C:\\carpeta\\» con concatenación manual rompía la comilla de cierre).
        var arguments = new List<string>
        {
            sourceDirectory, targetDirectory, sourceName,
            "/COPY:DAT", "/DCOPY:T", "/IS", "/IT", "/R:" + Math.Max(0, options.RetryCount),
            "/W:1", "/NJH", "/NJS", "/NP", "/NDL", "/NFL", "/NS", "/NC", "/XJ"
        };

        using var process = new Process
        {
            // Ruta completa: sin ella Windows busca robocopy en el directorio actual y en el PATH.
            StartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "robocopy.exe"))
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            }
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) throw new IOException("No se pudo iniciar Robocopy.");

        var reported = 0L;
        var suspended = false;
        try
        {
            while (!process.HasExited)
            {
                token.ThrowIfCancellationRequested();
                var shouldPause = _paused || IsItemPaused(item);
                if (shouldPause && !suspended)
                {
                    suspended = NtSuspendProcess(process.Handle) == 0;
                    if (!suspended) await WaitWhilePausedAsync(item, token).ConfigureAwait(false);
                }
                else if (!shouldPause && suspended)
                {
                    NtResumeProcess(process.Handle);
                    suspended = false;
                }

                if (ShouldSkip(item))
                {
                    TakeSkip(item);
                    try { process.Kill(true); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    throw new SkipRequestedException();
                }

                long copied = 0;
                try
                {
                    var info = new FileInfo(target);
                    if (info.Exists) copied = Math.Min(info.Length, length);
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

                if (copied > reported)
                {
                    Interlocked.Add(ref _doneBytes, copied - reported);
                    reported = copied;
                    item.TransferredBytes = copied;
                }
                await Task.Delay(120, CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            if (suspended) { try { NtResumeProcess(process.Handle); } catch (Exception errorAnotado) { FileLog.Anotar("reanudar proceso suspendido (Robocopy)", errorAnotado); } }
            if (token.IsCancellationRequested) { try { process.Kill(true); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); } }
        }

        var code = process.ExitCode;
        if (code >= 8) throw new IOException($"Robocopy terminó con el código {code}.");

        if (reported < length)
        {
            Interlocked.Add(ref _doneBytes, length - reported);
            item.TransferredBytes = length;
        }
    }

    private async Task NativeCopyAsync(string source, string target, TransferItem item, EngineOptions options, CancellationToken token)
    {
        await Task.Run(() =>
        {
            ClearReadOnly(target);
            var transferred = 0L;
            // El reloj del límite de velocidad se reinicia al reanudar: antes se medía desde
            // el inicio de la copia, así que tras una pausa el retardo salía enorme y la
            // reanudación avanzaba «superlento».
            var clock = Stopwatch.StartNew();
            var wasPaused = false;
            // Punto de partida del límite de velocidad. Antes se ponía «transferred = 0» al
            // reanudar y la siguiente vuelta sumaba OTRA VEZ todo lo ya copiado al total:
            // el porcentaje y la velocidad se disparaban y el tiempo restante se volvía loco.
            var limitBase = 0L;
            // Una excepción NO puede salir del callback de CopyFileExW: atravesar el código
            // nativo tumba el proceso. Se captura aquí, se devuelve Cancel a Windows y la
            // excepción se relanza en cuanto CopyFileExW retorna.
            Exception? callbackError = null;
            var routine = new NativeMethods.CopyProgressRoutine((_, totalTransferred, _, _, _, _, _, _, _) =>
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    var pausedNow = _paused || IsItemPaused(item);
                    if (wasPaused && !pausedNow)
                    {
                        // Al reanudar se descarta el tiempo en pausa del cálculo del límite.
                        clock.Restart();
                        limitBase = transferred;
                    }
                    wasPaused = pausedNow;
                    WaitWhilePaused(item, token);
                    if (ShouldSkip(item))
                    {
                        TakeSkip(item);
                        return NativeMethods.CopyProgressResult.Cancel;
                    }

                    var delta = totalTransferred - transferred;
                    if (delta > 0)
                    {
                        transferred = totalTransferred;
                        Interlocked.Add(ref _doneBytes, delta);
                        item.TransferredBytes = transferred;
                    }

                    if (options.SpeedLimitBytesPerSecond > 0)
                    {
                        // Mismo presupuesto compartido que el camino administrado (ver ThrottleDelayMs).
                        var restante = ThrottleDelayMs(delta, options.SpeedLimitBytesPerSecond);
                        // 3.1.3 (P3 17): la espera del limitador se corta al cancelar. Sigue dentro del callback síncrono
                        // (no se convierte a async), en tramos de 100 ms para atender pausa y salto.
                        while (restante > 0)
                        {
                            var trozo = Math.Min(restante, 100);
                            token.WaitHandle.WaitOne(trozo);
                            token.ThrowIfCancellationRequested();
                            restante -= trozo;
                            if (_paused || IsItemPaused(item) || ShouldSkip(item))
                            {
                                SoltarDeuda(options.SpeedLimitBytesPerSecond);
                                break;
                            }
                        }
                    }
                    return NativeMethods.CopyProgressResult.Continue;
                }
                catch (Exception ex)
                {
                    callbackError = ex;
                    return NativeMethods.CopyProgressResult.Cancel;
                }
            });

            // Ruta absoluta normalizada con prefijo \\?\ para superar MAX_PATH en la API nativa.
            // 3.2.6: COPY_FILE_NO_BUFFERING (0x1000) en TODAS las copias nativas: no llena la caché de páginas de
            // Windows con el archivo entero (en USB y en el mismo disco era lo que frenaba la copia). Si el sistema
            // rechaza el flag (ERROR_INVALID_PARAMETER = 87, antes de copiar nada), se reintenta sin él.
            var source0 = RutaParaApiNativa(source);
            var target0 = RutaParaApiNativa(target);
            var copied = NativeMethods.CopyFileExW(source0, target0, routine, IntPtr.Zero, IntPtr.Zero, NativeMethods.CopyFileNoBuffering);
            var error = copied ? 0 : Marshal.GetLastWin32Error();
            if (!copied && error == 87)
            {
                copied = NativeMethods.CopyFileExW(source0, target0, routine, IntPtr.Zero, IntPtr.Zero, 0);
                error = copied ? 0 : Marshal.GetLastWin32Error();
            }
            if (callbackError is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(callbackError).Throw();
            }
            if (!copied)
            {
                // ERROR_REQUEST_ABORTED: lo ha pedido el callback. Si fue «Detener», es cancelación.
                if (error == 1235)
                {
                    token.ThrowIfCancellationRequested();
                    throw new SkipRequestedException();
                }
                throw new IOException("CopyFileEx falló: " + new System.ComponentModel.Win32Exception(error).Message,
                    unchecked((int)0x80070000) | error);
            }
        }, token).ConfigureAwait(false);
    }

    /// <summary>Windows puede bloquear el archivo recién escrito mientras lo analiza el antivirus.</summary>
    /// <summary>Mueve un temporal sobre el destino. Espera con Task.Delay (no bloquea el hilo del motor).</summary>
    private static async Task MoveWithRetryAsync(string temp, string target)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (File.Exists(target)) ClearReadOnly(target);
                File.Move(temp, target, true);
                return;
            }
            catch (Exception ex) when (attempt < 6 && ex is IOException or UnauthorizedAccessException && !EsErrorPermanente(ex))
            {
                FileLog.Write($"Reintento {attempt + 1} al mover {temp}: {ex.Message}");
                await Task.Delay(150 * (attempt + 1)).ConfigureAwait(false);
            }
        }
    }

    private static async Task<Stream> OpenSourceReadAsync(string path, EngineOptions options, int bufferSize)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                    bufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && !EsErrorPermanente(ex))
            {
                last = ex;
                if (options.CopyLockedFiles)
                {
                    var backup = TryOpenWithBackupSemantics(path, bufferSize);
                    if (backup is not null) return backup;
                }
                await Task.Delay(120 * (attempt + 1)).ConfigureAwait(false);
            }
        }
        throw last ?? new IOException("No se pudo abrir el archivo: " + path);
    }

    private static Stream? TryOpenWithBackupSemantics(string path, int bufferSize)
    {
        var handle = NativeMethods.CreateFileW(path, NativeMethods.GenericRead, NativeMethods.FileShareAll,
            IntPtr.Zero, NativeMethods.OpenExisting, NativeMethods.FileFlagBackupSemantics | NativeMethods.FileFlagSequentialScan,
            IntPtr.Zero);
        if (handle.IsInvalid) return null;
        FileLog.Write("Abierto con permisos de copia de seguridad: " + path);
        return new FileStream(handle, FileAccess.Read, bufferSize);
    }

    private async Task TestAsync(TransferItem item, EngineOptions options, CancellationToken token)
    {
        var source = Path.GetFullPath(item.SourcePath);
        var algorithm = options.Verify == VerifyAlgorithm.None ? VerifyAlgorithm.Sha256 : options.Verify;
        if (!File.Exists(source)) throw new FileNotFoundException("No se encontró el archivo: " + source, source);

        var destinations = DestinationsFor(item, options).Where(path => !string.IsNullOrWhiteSpace(path)).ToList();
        if (destinations.Count == 0 && !string.IsNullOrWhiteSpace(item.DestinationPath))
        {
            var folder = Path.GetDirectoryName(item.DestinationPath);
            if (!string.IsNullOrEmpty(folder)) destinations.Add(folder);
        }
        var relative = string.IsNullOrWhiteSpace(item.RelativePath) ? Path.GetFileName(source) : item.RelativePath;

        item.State = ItemState.Verifying;
        var sourceHash = await Hashing.ComputeAsync(algorithm, source, token).ConfigureAwait(false);
        item.HashSource = Hashing.ToText(algorithm, sourceHash);

        var checkedTargets = 0;
        foreach (var destination in destinations)
        {
            var target = Path.Combine(destination, relative);
            if (!File.Exists(target))
                throw new FileNotFoundException("No se encontró la copia de destino: " + target, target);

            var targetHash = await Hashing.ComputeAsync(algorithm, target, token).ConfigureAwait(false);
            item.HashTarget = Hashing.ToText(algorithm, targetHash);
            item.DestinationPath = target;
            if (!Hashing.Equal(sourceHash, targetHash))
                throw new VerificacionFallidaException($"{Format.Algorithm(algorithm)} no coincide con el original en {target}.");
            checkedTargets++;
        }

        if (checkedTargets == 0) throw new IOException("No hay destinos que verificar.");
        Interlocked.Add(ref _doneBytes, Math.Max(0, item.SizeBytes));
        item.TransferredBytes = item.SizeBytes;
        item.State = ItemState.Running;
    }

    private async Task DeleteAsync(TransferItem item, EngineOptions options, CancellationToken token)
    {
        var source = Path.GetFullPath(item.SourcePath);
        var isDirectory = Directory.Exists(source);
        if (!isDirectory && !File.Exists(source))
            throw new FileNotFoundException("No se encontró el elemento: " + source, source);

        // El borrado seguro manda sobre la Papelera: enviar a la Papelera dejaría el contenido intacto.
        // AUDITORÍA 3.1.3 (P0 1): la RAÍZ puede ser un enlace (junction, enlace simbólico). Sobrescribir un
        // enlace de archivo escribe en su DESTINO, enumerar una junction recorre la carpeta real y enviar una
        // unión a la Papelera puede recorrer su contenido. Por eso se trata ANTES de la Papelera y del borrado.
        // Fail-closed: si los atributos no se pueden leer, EsPuntoDeReanalisis devuelve true y se conserva.
        if (EsPuntoDeReanalisis(source))
        {
            if (!isDirectory && options.SecureDeletePasses <= 0)
            {
                // Un enlace de ARCHIVO se borra (o se envía a la Papelera) como enlace: el destino no se toca.
                if (options.UseRecycleBin)
                {
                    if (!ShellFile.Recycle(source))
                        throw new IOException("Windows no pudo enviar el enlace a la Papelera de reciclaje.");
                }
                else
                {
                    DeleteFileForcibly(source);
                }
                item.TransferredBytes = item.SizeBytes;
                item.State = ItemState.Completed;
                Interlocked.Add(ref _doneBytes, Math.Max(0, item.SizeBytes));
                return;
            }
            FileLog.Write("Borrado omitido por seguridad (raíz con punto de reanálisis): " + source);
            throw new IOException("Omitido por seguridad: el origen es un enlace o unión (junction). No se ha borrado nada " +
                                  "y no se recorre el destino al que apunta. Borra el elemento real desde su carpeta.");
        }

        if (options.UseRecycleBin && options.SecureDeletePasses <= 0)
        {
            if (!ShellFile.Recycle(source))
                throw new IOException("Windows no pudo enviar el elemento a la Papelera de reciclaje.");
            item.TransferredBytes = item.SizeBytes;
            item.State = ItemState.Completed;
            Interlocked.Add(ref _doneBytes, Math.Max(0, item.SizeBytes));
            return;
        }

        if (!isDirectory)
        {
            // Si la sobrescritura falla, NO se hace borrado normal: el contenido seguiría en el disco.
            if (options.SecureDeletePasses > 0 && !SecureWipe(source, options.SecureDeletePasses))
                throw new IOException("No se pudo sobrescribir el archivo antes de borrarlo; no se ha borrado: " + source);
            DeleteFileForcibly(source);
            item.TransferredBytes = item.SizeBytes;
            Interlocked.Add(ref _doneBytes, Math.Max(0, item.SizeBytes));
            return;
        }

        // Enlaces, uniones y archivos de la nube que NO se copiaron (Saltar) se quedan en el origen.
        // Antes el borrado recursivo los eliminaba sin aviso: se conserva la carpeta y se dice por qué.
        // FAIL-CLOSED: todo lo que no se pueda enumerar o leer (permisos, errores de E/S) cuenta
        // como «se queda en el origen». Antes esos errores se tragaban y el borrado recursivo
        // final eliminaba también lo que nunca se llegó a copiar.
        var skippedLinks = new List<string>();
        foreach (var file in EnumerateFiles(source, skippedLinks.Add))
        {
            token.ThrowIfCancellationRequested();
            await WaitWhilePausedAsync(item, token).ConfigureAwait(false);
            var length = SafeLength(file);
            if (options.SecureDeletePasses > 0 && !SecureWipe(file, options.SecureDeletePasses))
            {
                // Sin sobrescritura no hay borrado normal: el archivo se queda y se dice al final.
                skippedLinks.Add(file);
                continue;
            }
            DeleteFileForcibly(file);
            item.TransferredBytes += length;
            Interlocked.Add(ref _doneBytes, length);
        }
        foreach (var directory in EnumerateDirectories(source, skippedLinks.Add).Reverse())
        {
            try { Directory.Delete(directory, false); } catch (Exception errorAnotado) { FileLog.Anotar("borrar carpeta del origen tras mover", errorAnotado); }
        }
        if (skippedLinks.Count > 0)
        {
            var names = string.Join(", ", skippedLinks.Take(3).Select(ruta => Path.GetFileName(ruta)));
            item.Error ??= $"Omitido por política: {skippedLinks.Count} elemento(s) no se han borrado " +
                           $"(enlaces, uniones, archivos especiales, o no se pudieron leer o sobrescribir: {names}{(skippedLinks.Count > 3 ? ", …" : string.Empty)}). " +
                           "La carpeta de origen no se borra.";
            FileLog.Write($"Mover: se conserva {source}; elementos no borrados: {skippedLinks.Count}");
            item.TransferredBytes = Math.Max(item.TransferredBytes, item.SizeBytes);
            return;
        }
        // Sin borrado recursivo: si queda algo dentro (algo que no se pudo ver o borrar), Windows
        // se niega y NO se elimina nada más. Así nunca se tira contenido sin verificar.
        Directory.Delete(source, false);
        item.TransferredBytes = Math.Max(item.TransferredBytes, item.SizeBytes);
    }

    private string? ResolveTarget(string source, string target, EngineOptions options, CancellationToken token)
    {
        if (Directory.Exists(target) && File.Exists(source))
            throw new IOException("Ya existe una carpeta con ese nombre: " + target);
        if (!File.Exists(target))
        {
            if (Directory.Exists(target)) throw new IOException("Ya existe una carpeta con ese nombre: " + target);
            // Otra copia de este motor ya escribe ese nombre (un «(1)» generado): se elige otro.
            if (_inFlightTargets.ContainsKey(target)) target = GetUniquePath(target);
            _inFlightTargets[target] = 0;
            return target;
        }

        var decision = DecideConflict(new FileInfo(source), new FileInfo(target), options);
        switch (decision)
        {
            case ConflictChoice.Overwrite:
                ClearReadOnly(target);
                _inFlightTargets[target] = 0;
                return target;
            case ConflictChoice.Skip:
                return null;
            case ConflictChoice.Cancel:
                _cts?.Cancel();
                throw new OperationCanceledException(token);
            default:
                var unique = GetUniquePath(target);
                _inFlightTargets[unique] = 0;
                return unique;
        }
    }

    private ConflictChoice DecideConflict(FileInfo source, FileInfo target, EngineOptions options)
    {
        // Si la ruta de origen y destino es idéntica, nunca sobrescribimos el origen:
        // preguntamos si se omite o si se crea una copia con nombre único.
        if (SameFilePath(source.FullName, target.FullName))
        {
            var samePathPrompt = ConflictResolver;
            if (samePathPrompt is null) return ConflictChoice.Skip;
            Interlocked.Increment(ref _waitingForUser);
            ConflictChoice samePathChoice;
            try
            {
                samePathChoice = samePathPrompt(new ConflictPrompt(source.FullName, target.FullName,
                    source.Length, target.Length, source.LastWriteTime, target.LastWriteTime));
            }
            finally { Interlocked.Decrement(ref _waitingForUser); }
            return samePathChoice switch
            {
                ConflictChoice.Rename or ConflictChoice.RenameAll => ConflictChoice.Rename,
                ConflictChoice.Cancel => ConflictChoice.Cancel,
                _ => ConflictChoice.Skip
            };
        }

        if (_stickyConflict.HasValue) return _stickyConflict.Value;

        switch (options.Conflict)
        {
            case ConflictPolicy.Overwrite: return ConflictChoice.Overwrite;
            case ConflictPolicy.Skip: return ConflictChoice.Skip;
            case ConflictPolicy.Rename: return ConflictChoice.Rename;
            case ConflictPolicy.OverwriteOlder:
                return source.LastWriteTimeUtc > target.LastWriteTimeUtc ? ConflictChoice.Overwrite : ConflictChoice.Skip;
            case ConflictPolicy.OverwriteSmaller:
                return source.Length < target.Length ? ConflictChoice.Overwrite : ConflictChoice.Skip;
            default:
                var resolver = ConflictResolver;
                if (resolver is null) return ConflictChoice.Rename;
                // Un cuadro cada vez (igual que con los errores): con varios archivos a la
                // vez salían varios cuadros y «aplicar a todos» solo valía para uno.
                lock (_promptGate)
                {
                    if (_stickyConflict.HasValue) return _stickyConflict.Value;
                    Interlocked.Increment(ref _waitingForUser);
                    ConflictChoice choice;
                    try
                    {
                        choice = resolver(new ConflictPrompt(source.FullName, target.FullName, source.Length, target.Length,
                            source.LastWriteTime, target.LastWriteTime));
                    }
                    finally { Interlocked.Decrement(ref _waitingForUser); }
                    if (choice == ConflictChoice.OverwriteAll) { _stickyConflict = ConflictChoice.Overwrite; return ConflictChoice.Overwrite; }
                    if (choice == ConflictChoice.SkipAll) { _stickyConflict = ConflictChoice.Skip; return ConflictChoice.Skip; }
                    // «Quedarme con los dos» también se puede aplicar al resto de repetidos.
                    if (choice == ConflictChoice.RenameAll) { _stickyConflict = ConflictChoice.Rename; return ConflictChoice.Rename; }
                    return choice;
                }
        }
    }

    private ErrorChoice DecideError(string file, Exception ex, int attempt, EngineOptions options, bool forcePrompt = false,
        string? target = null)
    {
        // «OMITIR TODOS» POR DELANTE DE TODO. Antes se miraba después de la política de
        // errores: con «Reintentar automáticamente» puesto, cada archivo que fallaba volvía
        // a intentarse cuatro veces con sus esperas ANTES de hacer caso al «omitir todos».
        // Con doscientos archivos rotos eso son minutos de copia a paso de tortuga.
        if (_stickyError == ErrorChoice.SkipAll) return ErrorChoice.Skip;
        if (_stickyError == ErrorChoice.Abort) return ErrorChoice.Abort;

        if (!forcePrompt)
        {
            switch (options.OnError)
            {
                case ErrorPolicy.Retry: return ErrorChoice.Retry;
                case ErrorPolicy.Skip: return ErrorChoice.Skip;
                case ErrorPolicy.Abort: return ErrorChoice.Abort;
            }
        }

        var resolver = ErrorResolver;
        if (resolver is null) return ErrorChoice.Skip;
        // De uno en uno: con varios archivos a la vez se abrían varios cuadros iguales y
        // responder en uno no callaba a los demás.
        lock (_promptGate)
        {
            if (_stickyError == ErrorChoice.SkipAll) return ErrorChoice.Skip;
            Interlocked.Increment(ref _waitingForUser);
            ErrorChoice choice;
            try { choice = resolver(new ErrorPrompt(file, Describe(ex, file, target), attempt)); }
            finally { Interlocked.Decrement(ref _waitingForUser); }
            if (choice == ErrorChoice.SkipAll) { _stickyError = ErrorChoice.SkipAll; return ErrorChoice.Skip; }
            if (choice == ErrorChoice.Abort) _stickyError = ErrorChoice.Abort;
            return choice;
        }
    }

    // PRESUPUESTO DE VELOCIDAD COMPARTIDO: todos los archivos y todos los hilos gastan del mismo total.
    // Antes el límite se dividía entre el paralelismo configurado: un archivo grande iba a 1/4 del límite
    // aunque los otros tres hilos estuvieran parados. Ahora un archivo solo ocupa lo que sobra.
    private readonly object _throttleGate = new();
    private long _throttleBytes;
    private long _throttleStartTicks;

    /// <summary>Registra bytes copiados y devuelve cuántos milisegundos esperar (como mucho 200) para respetar el límite.</summary>
    internal int ThrottleDelayMs(long bytes, long limitBytesPerSecond)
    {
        if (limitBytesPerSecond <= 0 || bytes <= 0) return 0;
        lock (_throttleGate)
        {
            if (_throttleStartTicks == 0) _throttleStartTicks = Stopwatch.GetTimestamp();
            var limit = (double)limitBytesPerSecond;
            var elapsed = Stopwatch.GetElapsedTime(_throttleStartTicks).TotalSeconds;
            // Tras una pausa no se acumulan más de 1 s de «ventaja»: si no, la reanudación iría sin freno.
            if (_throttleBytes / limit < elapsed - 1.0) _throttleBytes = (long)((elapsed - 1.0) * limit);
            _throttleBytes += bytes;
            var wait = (_throttleBytes / limit - elapsed) * 1000.0;
            // Sin tope pequeño: un bloque grande debe pagar su tiempo entero (antes se recortaba a 200 ms y con
            // varios hilos el límite de velocidad no frenaba nada). La espera se reparte en tramos (ver los llamadores).
            return wait <= 0 ? 0 : (int)Math.Min(wait, 60000.0);
        }
    }

    /// <summary>
    /// Tras una pausa o un salto, la espera que quedaba por cumplir NO se cobra después: el presupuesto
    /// del limitador vuelve a «lo que toca hasta ahora». Si no, la copia reanudada iría a tirones.
    /// </summary>
    internal void SoltarDeuda(long limitBytesPerSecond)
    {
        if (limitBytesPerSecond <= 0) return;
        lock (_throttleGate)
        {
            if (_throttleStartTicks == 0) return;
            var elapsed = Stopwatch.GetElapsedTime(_throttleStartTicks).TotalSeconds;
            var alDia = (long)(elapsed * limitBytesPerSecond);
            if (_throttleBytes > alDia) _throttleBytes = alDia;
        }
    }

    private async Task ThrottleAsync(long bytes, Stopwatch clock, EngineOptions options, CancellationToken token)
    {
        var restante = ThrottleDelayMs(bytes, options.SpeedLimitBytesPerSecond);
        // Tramos de 100 ms: la cancelación y la pausa se atienden durante la espera.
        while (restante > 0)
        {
            var trozo = Math.Min(restante, 100);
            await Task.Delay(trozo, token).ConfigureAwait(false);
            restante -= trozo;
            if (_paused)
            {
                SoltarDeuda(options.SpeedLimitBytesPerSecond);
                break;
            }
        }
    }

    private async Task WaitWhilePausedAsync(TransferItem item, CancellationToken token)
    {
        // CAMINO RÁPIDO: sin pausa no se toca nada. Esta comprobación se hace una vez por
        // bloque leído (miles de veces por segundo), así que no puede costar nada.
        if (!_paused && !IsItemPaused(item)) return;

        // SALTAR MANDA SOBRE LA PAUSA. La marca de «saltar» se mira DESPUÉS de esta espera,
        // así que con la copia parada el botón Saltar no hacía nada hasta darle a Reanudar.
        // Y si «Reordenar» la ha devuelto a la cola, deja de esperar (no se abre).
        while ((_paused || IsItemPaused(item)) && !ShouldSkip(item) && !_devolver.ContainsKey(item.Id))
        {
            if (IsItemPaused(item)) item.State = ItemState.Paused;
            token.ThrowIfCancellationRequested();
            // La pausa general despierta en el acto; la de un archivo suelto se comprueba
            // cuatro veces por segundo, que para un archivo parado a mano sobra.
            var wake = _resumeSignal.Task;
            // 120 ms: reanudar despierta en el acto por el aviso; el repaso periódico es
            // el que atiende «Saltar» y las pausas de un archivo suelto. No se puede
            // completar el aviso de reanudar para saltar: quedaría cumplido y el resto de
            // hilos giraría en vacío mientras durase la pausa.
            await Task.WhenAny(wake, Task.Delay(120, token)).ConfigureAwait(false);
        }
        if (item.State == ItemState.Paused) item.State = ItemState.Running;
    }

    private void WaitWhilePaused(TransferItem item, CancellationToken token)
    {
        if (!_paused && !IsItemPaused(item)) return;

        while ((_paused || IsItemPaused(item)) && !ShouldSkip(item))
        {
            if (IsItemPaused(item)) item.State = ItemState.Paused;
            token.ThrowIfCancellationRequested();
            try { _resumeGate.Wait(120, token); }
            catch (ObjectDisposedException) { Thread.Sleep(40); }
        }
        if (item.State == ItemState.Paused) item.State = ItemState.Running;
    }

    /// <summary>
    /// ¿Es un punto de reanálisis (junction, enlace simbólico…)? Fail-closed: si no se pueden leer los
    /// atributos, se responde que SÍ para no tocar nada a ciegas.
    /// </summary>
    internal static bool EsPuntoDeReanalisis(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return true; }
    }

    internal static IEnumerable<string> EnumerateFiles(string root, Action<string>? skipped = null)
    {
        // La raíz NUNCA se recorre si es un punto de reanálisis: su destino no es parte del elemento.
        if (EsPuntoDeReanalisis(root)) { skipped?.Invoke(root); yield break; }
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var directory = stack.Pop();
            string[] files;
            string[] children;
            try
            {
                files = Directory.GetFiles(directory);
                children = Directory.GetDirectories(directory);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
                // No se puede leer la carpeta: lo que contiene NO se ha visto, así que se reporta
                // como no borrable (antes se saltaba en silencio y luego se borraba igual).
                skipped?.Invoke(directory);
                continue;
            }

            foreach (var file in files)
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(file); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); skipped?.Invoke(file); continue; }
                if ((attributes & FileAttributes.ReparsePoint) == 0) yield return file;
                else skipped?.Invoke(file);
            }
            foreach (var child in children)
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(child); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); skipped?.Invoke(child); continue; }
                if ((attributes & FileAttributes.ReparsePoint) == 0) stack.Push(child);
                else skipped?.Invoke(child);
            }
        }
    }

    private static IEnumerable<string> EnumerateDirectories(string root, Action<string>? skipped = null)
    {
        if (EsPuntoDeReanalisis(root)) { skipped?.Invoke(root); yield break; }
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var directory = stack.Pop();
            string[] children;
            try { children = Directory.GetDirectories(directory); }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); skipped?.Invoke(directory); continue; }
            foreach (var child in children)
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(child); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); skipped?.Invoke(child); continue; }
                if ((attributes & FileAttributes.ReparsePoint) != 0) { skipped?.Invoke(child); continue; }
                yield return child;
                stack.Push(child);
            }
        }
    }

    /// <summary>
    /// Obliga a escribir a disco lo que el archivo tenga pendiente (FlushFileBuffers).
    /// Devuelve false si no se pudo confirmar: en ese caso el original NO debe borrarse.
    /// </summary>
    private static bool FlushFileToDisk(string path)
    {
        // P0 (1): ApplyMetadata copia «solo lectura» del origen al destino. Un archivo de solo lectura
        // no se puede abrir para escribir: el vaciado fallaba, el original NO se borraba y el «mover»
        // quedaba a medias. Se quita el atributo solo mientras dura el vaciado y se restaura después.
        FileAttributes? previos = null;
        try
        {
            if (File.Exists(path))
            {
                var atributos = File.GetAttributes(path);
                if ((atributos & FileAttributes.ReadOnly) != 0)
                {
                    previos = atributos;
                    File.SetAttributes(path, atributos & ~FileAttributes.ReadOnly);
                }
            }
            using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            file.Flush(true);
            return true;
        }
        catch (Exception ex)
        {
            FileLog.Write($"No se pudo vaciar a disco {path}: {ex.Message}");
            return false;
        }
        finally
        {
            if (previos is { } original)
            {
                // No se oculta: si no se pueden devolver los atributos, queda constancia en el registro.
                RestoreAttributes(path, original);
            }
        }
    }

    public static void DeleteFileForcibly(string path)
    {
        if (File.Exists(path))
        {
            ClearReadOnly(path);
            File.Delete(path);
        }
    }

    internal static bool SameFilePath(string first, string second)
    {
        try
        {
            var a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(first));
            var b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(second));
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            // Dos rutas distintas pueden ser el MISMO archivo (unión de directorio, unidad subst,
            // enlace duro, otro nombre de servidor). Entonces cuenta la identidad del archivo.
            return SameFileIdentity(a, b);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    /// <summary>
    /// Ruta lista para CopyFileExW/MoveFileExW: absoluta, normalizada (sin «.» ni «..») y con prefijo \\?\.
    /// Sin normalizar, una ruta relativa o con «..» falla o apunta a otro sitio en rutas largas.
    /// </summary>
    internal static string RutaParaApiNativa(string ruta) => RutaLarga(Path.GetFullPath(ruta));

    /// <summary>Ruta con prefijo \\?\ para las API de Windows que no aceptan más de 260 caracteres.</summary>
    internal static string RutaLarga(string ruta)
    {
        if (ruta.StartsWith(@"\\?\", StringComparison.Ordinal)) return ruta;
        if (ruta.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + ruta[2..];
        return Path.IsPathRooted(ruta) ? @"\\?\" + ruta : ruta;
    }

    /// <summary>¿Dos rutas existentes apuntan al mismo archivo en disco (mismo volumen e índice)?</summary>
    private static bool SameFileIdentity(string first, string second)
    {
        try
        {
            if (!File.Exists(first) || !File.Exists(second)) return false;
            using var a = NativeMethods.CreateFileW(RutaLarga(first), 0, NativeMethods.FileShareAll, IntPtr.Zero,
                NativeMethods.OpenExisting, NativeMethods.FileFlagBackupSemantics, IntPtr.Zero);
            using var b = NativeMethods.CreateFileW(RutaLarga(second), 0, NativeMethods.FileShareAll, IntPtr.Zero,
                NativeMethods.OpenExisting, NativeMethods.FileFlagBackupSemantics, IntPtr.Zero);
            if (a.IsInvalid || b.IsInvalid) return false;
            if (!NativeMethods.GetFileInformationByHandle(a, out var infoA)) return false;
            if (!NativeMethods.GetFileInformationByHandle(b, out var infoB)) return false;
            return infoA.VolumeSerialNumber == infoB.VolumeSerialNumber
                   && infoA.FileIndexHigh == infoB.FileIndexHigh
                   && infoA.FileIndexLow == infoB.FileIndexLow;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    /// <summary>
    /// ¿Origen y destino están en la MISMA unidad? Solo entonces se puede renombrar en vez
    /// de copiar. Se compara la raíz de la ruta (C:\, D:\, \\servidor\recurso).
    /// </summary>
    /// <summary>
    /// ¿Este elemento se MUEVE dentro del mismo volumen? Entonces XoPy lo hace con el renombrado de
    /// Windows (el mismo que usa el Explorador): es instantáneo y no ocupa espacio en el destino, así
    /// que no debe contar en la comprobación de espacio libre. Solo vale con UN destino: con destinos
    /// adicionales el movimiento se copia y sí hace falta espacio.
    /// </summary>
    internal static bool SeRenombraEnMismoVolumen(TransferItem item, OperationType fallback, string destinationRoot, bool unSoloDestino)
    {
        if (!unSoloDestino || item.Kind != ItemKind.File || string.IsNullOrWhiteSpace(item.SourcePath)) return false;
        if ((item.RequestedOperation ?? fallback) != OperationType.Move) return false;
        var root = string.IsNullOrWhiteSpace(item.DestinationRoot) ? destinationRoot : item.DestinationRoot!;
        return !string.IsNullOrWhiteSpace(root) && SameVolume(item.SourcePath, root);
    }

    /// <summary>
    /// REVISIÓN 3.1.2 (4): mover ARCHIVOS dentro del mismo volumen con el renombrado de Windows (MoveFileEx,
    /// el mismo que usa el Explorador): instantáneo y sin pasar por el motor. Devuelve lo que queda para el
    /// motor: otros volúmenes, carpetas, nombres ya ocupados (ahí manda la política de conflictos) y fallos.
    /// </summary>
    internal static List<TransferItem> RenombrarDentroDelVolumen(IEnumerable<TransferItem> items, string destination, out int renombrados)
    {
        renombrados = 0;
        var resto = new List<TransferItem>();
        foreach (var item in items)
        {
            var root = string.IsNullOrWhiteSpace(item.DestinationRoot) ? destination : item.DestinationRoot!;
            if (item.Kind != ItemKind.File || (item.RequestedOperation ?? item.Operation) != OperationType.Move
                || item.State != ItemState.Pending || string.IsNullOrWhiteSpace(item.SourcePath)
                || string.IsNullOrWhiteSpace(root) || !File.Exists(item.SourcePath) || !SameVolume(item.SourcePath, root))
            {
                resto.Add(item);
                continue;
            }
            try
            {
                var relative = string.IsNullOrWhiteSpace(item.RelativePath) ? Path.GetFileName(item.SourcePath) : item.RelativePath;
                var target = Path.Combine(root, relative);
                if (SameFilePath(item.SourcePath, target) || File.Exists(target))
                {
                    resto.Add(item);
                    continue;
                }
                var folder = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                if (!TryFastMove(item.SourcePath, target, out var avisoAtributos))
                {
                    resto.Add(item);
                    continue;
                }
                item.DestinationPath = target;
                item.TransferredBytes = Math.Max(0, item.SizeBytes);
                item.Error = avisoAtributos;
                item.State = ItemState.Completed;
                renombrados++;
            }
            catch (Exception ex)
            {
                FileLog.Write($"Renombrado dentro del volumen falló ({ex.Message}); pasa al motor: {item.SourcePath}");
                resto.Add(item);
            }
        }
        return resto;
    }

    internal static bool SameVolume(string source, string target)
    {
        try
        {
            var a = Storage.IdentidadDeVolumen(source);
            var b = Storage.IdentidadDeVolumen(target);
            return a != "?" && b != "?" && !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    /// <summary>
    /// Mueve con el renombrado de Windows (instantáneo dentro del mismo disco). Si el
    /// destino ya existe se le quitan los atributos que lo protegen y se sustituye. Si no
    /// se puede, devuelve false y se usa el camino normal de copiar y borrar.
    /// </summary>
    /// <summary>
    /// AUDITORÍA 3.1.3 (P1 7). Atributos (solo lectura, oculto, sistema) en los tres sitios que pueden verse afectados:
    ///  - ORIGEN: se quitan lo justo para renombrar. Si el renombrado falla, se devuelven (si no, el origen queda alterado).
    ///  - DESTINO PREVIO: se quitan lo justo para poder reemplazarlo. Si el renombrado falla, el destino sigue
    ///    existiendo y se le DEVUELVEN sus atributos (antes quedaba sin ellos).
    ///  - DESTINO NUEVO: recibe los atributos del origen. Si esto falla después de mover, el archivo SÍ está en el
    ///    destino: es el caso «movido pero no restaurado». Se devuelve true con un aviso (<paramref name="aviso"/>) y
    ///    el elemento queda Completado con ese texto; NO se revierte el movimiento ni se oculta el fallo.
    /// Devuelve false si no se movió nada (entonces el llamador usa el camino normal de copiar y borrar).
    /// </summary>
    internal static bool TryFastMove(string source, string target, out string? aviso)
    {
        aviso = null;
        FileAttributes? atributosDestinoPrevio = null;
        FileAttributes? atributosOrigenGuardados = null;
        try
        {
            // Si el destino ES el mismo archivo que el origen, no se toca nada: antes se borraba
            // el destino (que era el origen) y el renombrado fallaba: archivo perdido.
            if (SameFilePath(source, target)) return false;
            // El renombrado con reemplazo es atómico: el destino anterior sigue intacto hasta que el
            // nuevo está en su sitio. Solo se quitan los atributos que lo bloquean.
            if (File.Exists(target))
            {
                atributosDestinoPrevio = File.GetAttributes(target);
                ClearReadOnly(target);
            }
            // P0 (1b): los atributos del origen (solo lectura, oculto…) se quitan para poder renombrar y
            // DEBEN volver al destino tras el renombrado. Antes se perdían en silencio.
            var atributosOrigen = File.Exists(source) ? File.GetAttributes(source) : (FileAttributes)0;
            atributosOrigenGuardados = atributosOrigen;
            ClearReadOnly(source);
            const int replaceExisting = 0x1;
            const int writeThrough = 0x8;
            if (NativeMethods.MoveFileExW(RutaParaApiNativa(source), RutaParaApiNativa(target), replaceExisting | writeThrough))
            {
                if (!RestoreAttributes(target, atributosOrigen))
                {
                    aviso = "Movido, pero no se pudieron restaurar sus atributos (solo lectura/oculto/sistema). " +
                            "El archivo está en el destino; revisa sus atributos.";
                    FileLog.Write($"Movido pero no restaurado (atributos {atributosOrigen}): {target}");
                }
                return true;
            }
            var error = Marshal.GetLastWin32Error();
            // NO movido: el origen vuelve a sus atributos y el destino previo a los suyos.
            if (atributosOrigenGuardados is { } o && o != 0 && !RestoreAttributes(source, o))
                FileLog.Write($"No se pudieron devolver los atributos al origen tras un renombrado fallido: {source}");
            if (atributosDestinoPrevio is { } d && File.Exists(target) && !RestoreAttributes(target, d))
                FileLog.Write($"No se pudieron devolver los atributos al destino previo: {target}");
            FileLog.Write($"El renombrado rápido no se pudo hacer (win32={error}); se copia y se borra: {source}");
            return false;
        }
        catch (Exception ex)
        {
            FileLog.Write($"El renombrado rápido falló ({ex.Message}); se copia y se borra: {source}");
            return false;
        }
    }

    /// <summary>
    /// Quita del archivo los atributos que IMPIDEN sobrescribirlo: solo lectura, oculto y
    /// de sistema. Windows devuelve «Acceso denegado (5)» al copiar encima de un archivo
    /// oculto o de sistema aunque haya permisos de sobra, y así es como 209 archivos de una
    /// carpeta de juego fallaban uno detrás de otro en la segunda copia.
    /// </summary>
    /// <summary>Devuelve al destino los atributos del origen (sin los que no se copian: carpeta, enlace).</summary>
    /// <summary>Devuelve true si los atributos quedaron aplicados (o no había nada que aplicar). false = fallo real, registrado.</summary>
    internal static bool RestoreAttributes(string path, FileAttributes attributes)
    {
        try
        {
            if (attributes == 0 || !File.Exists(path)) return true;
            File.SetAttributes(path, attributes & ~(FileAttributes.ReparsePoint | FileAttributes.Directory));
            return true;
        }
        catch (Exception ex)
        {
            FileLog.Write($"No se pudieron restaurar los atributos ({attributes}) en {path}: {ex.Message}");
            return false;
        }
    }

    private static void ClearReadOnly(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var attributes = File.GetAttributes(path);
            const FileAttributes blocking = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System;
            if ((attributes & blocking) != 0)
                File.SetAttributes(path, attributes & ~blocking);
        }
        catch (Exception errorAnotado) { FileLog.Anotar("restaurar atributos tras mover", errorAnotado); }
    }

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return 0; }
    }

    private string GetUniquePath(string path)
    {
        var directory = Path.GetDirectoryName(path) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var i = 1; i < 10000; i++)
        {
            var candidate = Path.Combine(directory, $"{name} ({i}){extension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate) && !_inFlightTargets.ContainsKey(candidate)) return candidate;
        }
        return path;
    }

    // ---------------------------------------------------------------- permisos de Windows

    /// <summary>
    /// ¿Se puede escribir DE VERDAD en esta carpeta? No vale mirar los permisos: con el
    /// «Acceso controlado a carpetas» de Windows los permisos están bien y la escritura
    /// se bloquea igual. Se comprueba creando un archivo diminuto que se borra solo.
    /// </summary>
    public static bool CanWriteInFolder(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return false;
            var probe = Path.Combine(folder, ".xopy-prueba-" + Guid.NewGuid().ToString("N")[..8] + ".tmp");
            using var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 512,
                FileOptions.DeleteOnClose);
            stream.WriteByte(0);
            return true;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    /// <summary>
    /// ¿Está activado el «Acceso controlado a carpetas» (protección contra ransomware de
    /// Seguridad de Windows)? Cuando lo está, NINGÚN programa que no esté en su lista
    /// puede escribir en el Escritorio, Documentos, Imágenes, Vídeos ni Música, y Windows
    /// contesta siempre «Acceso denegado (error 5)» sin decir por qué.
    /// </summary>
    public static bool ControlledFolderAccessEnabled()
    {
        var keys = new[]
        {
            @"SOFTWARE\Microsoft\Windows Defender\Windows Defender Exploit Guard\Controlled Folder Access",
            @"SOFTWARE\Policies\Microsoft\Windows Defender\Windows Defender Exploit Guard\Controlled Folder Access"
        };
        foreach (var key in keys)
        {
            try
            {
                using var registry = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key);
                if (registry?.GetValue("EnableControlledFolderAccess") is int value && value != 0) return true;
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        return false;
    }

    /// <summary>
    /// True si la carpeta está en Windows o en Archivos de programa: ahí el usuario normal no puede
    /// escribir y hace falta ejecutar XoPy como administrador o elegir otra carpeta.
    /// </summary>
    public static bool IsProtectedSystemFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        try
        {
            var full = Path.GetFullPath(folder);
            return IsInside(full.TrimEnd('\\'), Environment.SpecialFolder.Windows) ||
                   IsInside(full.TrimEnd('\\'), Environment.SpecialFolder.ProgramFiles) ||
                   IsInside(full.TrimEnd('\\'), Environment.SpecialFolder.ProgramFilesX86);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static bool IsInside(string folder, Environment.SpecialFolder special)
    {
        try
        {
            var root = Environment.GetFolderPath(special);
            if (string.IsNullOrEmpty(root)) return false;
            root = Path.GetFullPath(root).TrimEnd('\\');
            return folder.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                   folder.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    /// <summary>
    /// Explicación concreta de por qué Windows no deja escribir en una carpeta, o null si
    /// no hay nada especial que contar. Es la diferencia entre «acceso denegado» a secas y
    /// saber qué tocar para arreglarlo.
    /// </summary>
    public static string? ProtectedFolderHint(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder)) return null;
            var full = Path.GetFullPath(folder).TrimEnd('\\');

            var personal = IsInside(full, Environment.SpecialFolder.Desktop)
                           || IsInside(full, Environment.SpecialFolder.MyDocuments)
                           || IsInside(full, Environment.SpecialFolder.MyPictures)
                           || IsInside(full, Environment.SpecialFolder.MyVideos)
                           || IsInside(full, Environment.SpecialFolder.MyMusic)
                           || IsInside(full, Environment.SpecialFolder.Favorites);
            if (personal && ControlledFolderAccessEnabled())
                return "CAUSA MÁS PROBABLE: el «Acceso controlado a carpetas» de Seguridad de Windows " +
                       "(protección contra ransomware) está ACTIVADO. Bloquea a cualquier programa que no esté " +
                       "en su lista blanca cuando escribe en el Escritorio, Documentos, Imágenes, Vídeos o Música, " +
                       "y responde siempre «acceso denegado». Solución: en XoPy, menú Herramientas → " +
                       "«Permitir XoPy en el acceso controlado a carpetas», o a mano en Seguridad de Windows → " +
                       "Protección contra virus y amenazas → Protección contra ransomware → " +
                       "Permitir una aplicación a través del Acceso controlado a carpetas → XoPy.exe.";

            if (IsInside(full, Environment.SpecialFolder.Windows) ||
                IsInside(full, Environment.SpecialFolder.ProgramFiles) ||
                IsInside(full, Environment.SpecialFolder.ProgramFilesX86))
                return "Es una carpeta protegida del sistema (Windows o Archivos de programa): hace falta " +
                       "XoPy ya se ejecuta como administrador; si aun así Windows lo deniega, revisa la " +
                       "protección de carpetas o copia a otra carpeta.";

            if (personal)
                return "Es una de tus carpetas personales y Windows está denegando la escritura. " +
                       "Suele ser el antivirus o la protección contra ransomware; también puede ser que la " +
                       "carpeta esté sincronizada con OneDrive y sin conexión.";
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return null;
    }

    /// <summary>
    /// Mensaje completo para un «acceso denegado» sabiendo de dónde a dónde se copiaba:
    /// dice si el problema está al LEER el origen o al ESCRIBIR en el destino, que es lo
    /// único que de verdad ayuda a arreglarlo.
    /// </summary>
    public static string DescribeAccessDenied(string? source, string? target)
    {
        var text = new StringBuilder();
        var sourceReadable = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(source) && File.Exists(source))
            {
                try
                {
                    using var probe = new FileStream(source, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); sourceReadable = false; }
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        var folder = string.Empty;
        try { folder = Path.GetDirectoryName(target ?? string.Empty) ?? string.Empty; }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        var folderWritable = string.IsNullOrEmpty(folder) || CanWriteInFolder(folder);

        if (!sourceReadable)
        {
            text.Append("Acceso denegado (error 5) AL LEER EL ARCHIVO DE ORIGEN. Windows no deja abrirlo con tu usuario: ");
            text.Append("puede ser de otro usuario o de una instalación antigua. ");
            text.Append("Activa «Saltar permisos» en Opciones.");
        }
        else if (!folderWritable)
        {
            text.Append("Acceso denegado (error 5) AL ESCRIBIR EN LA CARPETA DE DESTINO:\n");
            text.Append(folder);
            var hint = ProtectedFolderHint(folder);
            text.Append("\n\n");
            text.Append(hint ?? "Comprueba que la unidad no esté llena ni en solo lectura y que tengas permiso de escritura en esa carpeta.");
        }
        else
        {
            text.Append("Acceso denegado (error 5). Se ha reintentado automáticamente. ");
            text.Append("El archivo de destino puede estar abierto en otro programa, protegido por el antivirus ");
            text.Append("o marcado como de solo lectura. Si el archivo de origen está bloqueado, activa ");
            text.Append("«Saltar permisos» en Opciones.");
            var hint = ProtectedFolderHint(folder);
            if (hint is not null) text.Append("\n\n").Append(hint);
        }

        // DATOS CONCRETOS, no sospechas. En la carpeta se puede escribir (acabamos de
        // probarlo) pero ESTE archivo falla: casi siempre es el archivo que ya está ahí con
        // atributos que Windows no deja sobrescribir, un resto «.xopy-part» de un intento
        // anterior, o una carpeta sincronizada con OneDrive. Se dice tal cual, para no
        // tener que adivinarlo.
        var facts = AccessFacts(source, target, folder);
        if (facts.Length > 0) text.Append("\n\n").Append(facts);
        return text.ToString();
    }

    /// <summary>
    /// Lo que se sabe del destino cuando Windows dice «acceso denegado»: si el archivo ya
    /// existía y con qué atributos, si quedó un trozo de copia anterior y si la carpeta la
    /// lleva OneDrive. Es la información que convierte «acceso denegado» en algo que se
    /// puede arreglar.
    /// </summary>
    private static string AccessFacts(string? source, string? target, string folder)
    {
        var lines = new List<string>();
        try
        {
            if (!string.IsNullOrWhiteSpace(target) && File.Exists(target))
            {
                var attributes = File.GetAttributes(target);
                var marks = new List<string>();
                if ((attributes & FileAttributes.ReadOnly) != 0) marks.Add("solo lectura");
                if ((attributes & FileAttributes.Hidden) != 0) marks.Add("oculto");
                if ((attributes & FileAttributes.System) != 0) marks.Add("de sistema");
                if ((attributes & FileAttributes.Offline) != 0) marks.Add("sin descargar (OneDrive)");
                lines.Add("· El archivo ya existe en el destino" +
                          (marks.Count > 0 ? " y está marcado como " + string.Join(", ", marks) + "." : "."));
            }

            var leftover = Path.Combine(folder, TempName(Path.GetFileName(target ?? string.Empty), "xopy-part"));
            if (File.Exists(leftover))
                lines.Add("· Hay un resto de una copia anterior en la carpeta (" + Path.GetFileName(leftover) + ").");

            var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
            if (!string.IsNullOrWhiteSpace(oneDrive) && !string.IsNullOrEmpty(folder) &&
                folder.StartsWith(oneDrive.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                lines.Add("· La carpeta de destino la sincroniza OneDrive: pon sus archivos «siempre disponibles» o copia fuera de OneDrive.");

            if (!string.IsNullOrWhiteSpace(source) && File.Exists(source))
            {
                var attributes = File.GetAttributes(source);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                    lines.Add("· El archivo de origen es de solo lectura, así que la copia nace también de solo lectura.");
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return lines.Count == 0 ? string.Empty : "Lo que ve XoPy:\n" + string.Join("\n", lines);
    }

    /// <summary>
    /// Mete a XoPy en la lista blanca del «Acceso controlado a carpetas». Necesita permisos
    /// de administrador: Windows pedirá confirmación.
    /// </summary>
    public static bool TryAllowInControlledFolderAccess(out string message)
    {
        try
        {
            var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(exe))
            {
                message = "No se pudo averiguar la ruta de XoPy.exe.";
                return false;
            }

            var command = "Add-MpPreference -ControlledFolderAccessAllowedApplications '" + exe.Replace("'", "''") + "'";
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"" + command + "\"")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var process = Process.Start(info);
            process?.WaitForExit(30000);
            var ok = process is { ExitCode: 0 };
            message = ok
                ? "XoPy ya está permitido en el Acceso controlado a carpetas. Vuelve a intentar la copia."
                : "Windows no aceptó la orden (¿se canceló el aviso de administrador?). " +
                  "Puedes hacerlo a mano en Seguridad de Windows → Protección contra ransomware.";
            FileLog.Write("Acceso controlado a carpetas: permitir XoPy -> " + (ok ? "correcto" : "fallido"));
            return ok;
        }
        catch (Exception ex)
        {
            message = "No se pudo cambiar el Acceso controlado a carpetas: " + ex.Message;
            return false;
        }
    }

    /// <summary>Como <see cref="Describe(Exception)"/>, pero sabiendo el origen y el destino.</summary>
    public static string Describe(Exception ex, string? source, string? target)
    {
        var code = Win32CodeOf(ex);
        // ¿QUIÉN LO TIENE COGIDO? Windows lo sabe (es lo que usa el instalador para pedirte
        // que cierres el Word) y hasta ahora no se lo preguntábamos: el usuario se quedaba
        // con un «otro programa» que no le decía a qué ventana ir.
        if (code is 32 or 33 or 1224)
        {
            var quien = LockFinder.Sentence(source);
            if (quien.Length == 0 && !string.IsNullOrWhiteSpace(target)) quien = LockFinder.Sentence(target);
            if (quien.Length > 0) return Describe(ex) + "\n\n" + quien;
        }
        // Al cortar o mover, el original no se borra hasta que la copia esté confirmada. Si ya había un
        // archivo en el destino, se dice qué queda intacto y qué hace cada opción, ANTES de elegir.
        if (IsDiskFullErrorCode(code) && !string.IsNullOrEmpty(target) && File.Exists(target))
        {
            return Describe(ex) + "\n\nEl archivo que ya había en el destino sigue intacto y el original no se ha borrado." +
                   "\nOpciones:" +
                   "\n· Reintentar: cuando liberes espacio, se continúa desde donde se quedó el trozo guardado." +
                   "\n· Omitir: deja este archivo como está; en Mover, el original se queda donde estaba." +
                   "\n· Omitir todos: lo mismo con los siguientes que fallen por espacio." +
                   "\n· Detener: para la lista; lo ya copiado se conserva.";
        }
        if (ex is UnauthorizedAccessException || code == 5) return DescribeAccessDenied(source, target);
        if (code == 87 || code == 123)
            return "La ruta de destino no es válida:\n" + (target ?? "(sin destino)") +
                   "\nRevisa que no tenga caracteres prohibidos (: * ? \" < > |), que no acabe en espacio o en punto " +
                   "y que la unidad esté conectada.";
        return Describe(ex);
    }

    public static string Describe(Exception ex)
    {
        var code = Win32CodeOf(ex);
        if (ex is PathTooLongException)
            return "La ruta es demasiado larga (más de 260 caracteres). Acorta los nombres de carpeta.";
        if (ex is DirectoryNotFoundException)
            return "No se encontró la carpeta de origen o de destino.";
        if (ex is UnauthorizedAccessException || code == 5)
            return "Acceso denegado (error 5). Se ha reintentado automáticamente: cierra el archivo en otros programas, " +
                   "comprueba que el destino no sea una carpeta protegida (Windows, Program Files) y que la unidad no esté llena ni en solo lectura. " +
                   "Si el archivo está bloqueado, activa «Saltar permisos» en Opciones.";
        if (code is 32 or 33)
            return "El archivo está siendo usado por otro programa (error " + code + ") y no se ha podido abrir. " +
                   "Ciérralo y vuelve a intentarlo: XoPy reintenta automáticamente varias veces.";
        if (code == 1224)
            return "No se puede mover el archivo mientras otro programa lo tiene abierto (error 1224).";
        if (IsDiskFullErrorCode(code))
            return $"No hay espacio suficiente en el disco de destino (error {code}).";
        if (code == 1235)
            return "La copia se canceló.";
        if (code == 87 || code == 123)
            return "La ruta de destino no es válida. Revisa si el destino es la raíz de un disco o una unidad desconectada.";
        return ex.Message + (code != 0 ? $" (error {code})" : string.Empty);
    }

    /// <summary>
    /// ¿Hace falta quitar el antiguo para que quepa el nuevo? Sí si el disco no tiene sitio para lo que falta
    /// del nuevo (<paramref name="falta"/>) pero sí lo tendría sumando el antiguo (<paramref name="antiguo"/>).
    /// Si ni así cabe, devuelve false y el antiguo no se toca.
    /// </summary>
    internal static bool PuedeQuitarElAntiguo(long libre, long falta, long antiguo)
        => libre >= 0 && falta > 0 && libre < falta && libre + antiguo >= falta;

    /// <summary>Bytes libres en la unidad de una carpeta, o -1 si no se puede saber.</summary>
    internal static long FreeBytesFor(string folder)
    {
        try
        {
            // Se pregunta por la CARPETA: un volumen montado en una carpeta tiene su propio espacio, y la
            // raíz de la unidad padre daría otra cifra (y se borraría un antiguo sin necesidad). Si la carpeta
            // aún no existe, se mira la más cercana que exista.
            var carpeta = Path.GetFullPath(folder);
            while (!Directory.Exists(carpeta))
            {
                var padre = Path.GetDirectoryName(carpeta);
                if (string.IsNullOrEmpty(padre) || string.Equals(padre, carpeta, StringComparison.OrdinalIgnoreCase)) break;
                carpeta = padre;
            }
            if (!NativeMethods.GetDiskFreeSpaceExW(carpeta, out var libre, out _, out _)) return -1;
            return libre > long.MaxValue ? long.MaxValue : (long)libre;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return -1; }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (Exception errorAnotado) { FileLog.Anotar("borrar archivo temporal", errorAnotado); }
        // Un trozo «.xopy-part» que se borra se lleva consigo su «.xopy-part.id»: antes, al borrar el
        // trozo por cualquier otra ruta (verificación fallida, copia sin reanudar, restos), el id quedaba suelto.
        if (path.EndsWith(".xopy-part", StringComparison.OrdinalIgnoreCase))
        {
            try { if (File.Exists(path + ".id")) File.Delete(path + ".id"); } catch (Exception errorAnotado) { FileLog.Anotar("borrar archivo temporal de identidad", errorAnotado); }
        }
    }

    /// <summary>
    /// Sobrescribe el contenido antes de borrar (borrado seguro). Devuelve false si no se pudo
    /// sobrescribir: quien llama NO debe seguir con un borrado normal.
    /// </summary>
    private static bool SecureWipe(string path, int passes)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0) return true;
            ClearReadOnly(path);
            var length = info.Length;
            var buffer = new byte[1024 * 1024];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None, buffer.Length);
            for (var pass = 0; pass < Math.Max(1, passes); pass++)
            {
                stream.Position = 0;
                var remaining = length;
                while (remaining > 0)
                {
                    var chunk = (int)Math.Min(buffer.Length, remaining);
                    Random.Shared.NextBytes(buffer.AsSpan(0, chunk));
                    stream.Write(buffer, 0, chunk);
                    remaining -= chunk;
                }
                stream.Flush(true);
            }
            FileLog.Write($"Borrado seguro ({passes} pasada(s)): {path}");
            return true;
        }
        catch (Exception ex)
        {
            FileLog.Write("No se pudo sobrescribir " + path + ": " + ex.Message);
            return false;
        }
    }
}

/// <summary>
/// Qué clase de disco hay detrás de una ruta. Sirve para una sola decisión, pero
/// importante: en un disco que gira, copiar varios archivos a la vez dentro de la misma
/// unidad lo hace MÁS LENTO (el cabezal se pasa el rato yendo y viniendo); en un SSD o un
/// NVMe es justo al revés. Se pregunta a Windows por la «penalización por búsqueda», que
/// es como lo distingue él, y se recuerda la respuesta por unidad.
/// </summary>
public static class Storage
{
    /// <summary>
    /// Unidad EXTRAÍBLE (memoria USB, tarjeta, disco USB). Escribir varios archivos a la vez en
    /// una memoria flash no acelera: se pelean por el mismo controlador y cada escritura
    /// pequeña cuesta más. Por eso el reparto de hilos la trata como a un mecánico.
    /// </summary>
    /// <summary>
    /// Identidad del VOLUMEN donde está la ruta (3.1.3, P2 15). Resuelve la ruta final (junciones y uniones
    /// incluidas), busca el punto de montaje y devuelve el GUID del volumen. Si algo falla, devuelve la letra o
    /// el recurso de red: nunca «mismo volumen» por error (dos textos distintos no coinciden).
    /// </summary>
    public static string IdentidadDeVolumen(string path)
    {
        var raiz = RaizTextual(path);
        try
        {
            var completa = Path.GetFullPath(path);
            if (raiz.StartsWith("\\\\", StringComparison.Ordinal)) return raiz;
            var dir = Directory.Exists(completa) ? completa : (Path.GetDirectoryName(completa) ?? raiz);
            while (!Directory.Exists(dir) && Path.GetDirectoryName(dir) is { Length: > 0 } padre) dir = padre;
            return VolumenCache.GetOrAdd(dir, d => ResolverVolumen(d, raiz));
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return raiz; }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> VolumenCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static string RaizTextual(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return string.IsNullOrEmpty(root) ? "?" : root.TrimEnd('\\');
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return "?"; }
    }

    private static string ResolverVolumen(string dir, string respaldo)
    {
        try
        {
            using var handle = NativeMethods.CreateFileW(dir, 0x80, NativeMethods.FileShareAll, IntPtr.Zero,
                NativeMethods.OpenExisting, NativeMethods.FileFlagBackupSemantics, IntPtr.Zero);
            if (handle.IsInvalid) return respaldo;
            var final = new System.Text.StringBuilder(1024);
            var n = NativeMethods.GetFinalPathNameByHandleW(handle, final, 1024, 0);
            if (n == 0 || n >= 1024) return respaldo;
            var ruta = final.ToString();
            if (ruta.StartsWith("\\\\?\\", StringComparison.Ordinal)) ruta = ruta.Substring(4);
            if (ruta.StartsWith("UNC\\", StringComparison.OrdinalIgnoreCase)) return respaldo;
            var montaje = new System.Text.StringBuilder(1024);
            if (!NativeMethods.GetVolumePathNameW(ruta, montaje, 1024)) return respaldo;
            var volumen = new System.Text.StringBuilder(100);
            if (!NativeMethods.GetVolumeNameForVolumeMountPointW(montaje.ToString(), volumen, 100)) return respaldo;
            var guid = volumen.ToString();
            return string.IsNullOrEmpty(guid) ? respaldo : guid.ToUpperInvariant();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return respaldo; }
    }

    public static bool IsRemovable(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || root.StartsWith("\\\\", StringComparison.Ordinal)) return false;
            return new System.IO.DriveInfo(root).DriveType == System.IO.DriveType.Removable;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>true si la unidad de esa ruta es un disco mecánico (o no se ha podido averiguar y parece serlo).</summary>
    public static bool IsSpinningDisk(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return false;
            // Una ruta de red no es «la misma unidad» en el sentido que nos importa.
            if (root.StartsWith("\\\\", StringComparison.Ordinal)) return false;
            return Cache.GetOrAdd(root, Probe);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> UsbCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// true si el disco de esa ruta va por bus USB. Un disco USB externo casi siempre sale como
    /// «fijo» (no «extraíble»), así que la comprobación de DriveType no lo veía: copiaba con varios
    /// hilos y era más lento que con uno. Aquí se pregunta el tipo de bus de verdad.
    /// </summary>
    public static bool IsUsbBus(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root) || root.StartsWith("\\\\", StringComparison.Ordinal)) return false;
            return UsbCache.GetOrAdd(root, ProbeUsb);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static bool ProbeUsb(string root)
    {
        try
        {
            var letter = root.TrimEnd('\\');
            if (letter.Length < 2) return false;
            using var handle = NativeMethods.CreateFileW("\\\\.\\" + letter, 0,
                NativeMethods.FileShareAll, IntPtr.Zero, NativeMethods.OpenExisting, 0, IntPtr.Zero);
            if (handle.IsInvalid) return false;

            var query = new NativeMethods.StoragePropertyQuery
            {
                PropertyId = NativeMethods.StorageDeviceProperty,
                QueryType = NativeMethods.PropertyStandardQuery,
                AdditionalParameters = new byte[1]
            };
            var querySize = Marshal.SizeOf<NativeMethods.StoragePropertyQuery>();
            const int resultSize = 1024;
            var queryPtr = Marshal.AllocHGlobal(querySize);
            var resultPtr = Marshal.AllocHGlobal(resultSize);
            try
            {
                Marshal.StructureToPtr(query, queryPtr, false);
                for (var i = 0; i < resultSize; i += 4) Marshal.WriteInt32(resultPtr, i, 0);
                var ok = NativeMethods.DeviceIoControl(handle, NativeMethods.IoctlStorageQueryProperty,
                    queryPtr, (uint)querySize, resultPtr, (uint)resultSize, out _, IntPtr.Zero);
                if (!ok) return false;
                // STORAGE_DEVICE_DESCRIPTOR: el campo BusType va en el desplazamiento 28.
                var busType = Marshal.ReadInt32(resultPtr, 28);
                var usb = busType == NativeMethods.BusTypeUsb;
                FileLog.Write($"Unidad {root}: bus {busType}{(usb ? " (USB: de uno en uno)" : string.Empty)}.");
                return usb;
            }
            finally
            {
                Marshal.FreeHGlobal(queryPtr);
                Marshal.FreeHGlobal(resultPtr);
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static bool Probe(string root)
    {
        try
        {
            var letter = root.TrimEnd('\\');
            if (letter.Length < 2) return false;
            using var handle = NativeMethods.CreateFileW("\\\\.\\" + letter, 0,
                NativeMethods.FileShareAll, IntPtr.Zero, NativeMethods.OpenExisting, 0, IntPtr.Zero);
            if (handle.IsInvalid) return false;

            var query = new NativeMethods.StoragePropertyQuery
            {
                PropertyId = NativeMethods.StorageDeviceSeekPenaltyProperty,
                QueryType = NativeMethods.PropertyStandardQuery
            };
            var querySize = Marshal.SizeOf<NativeMethods.StoragePropertyQuery>();
            var resultSize = Marshal.SizeOf<NativeMethods.DeviceSeekPenaltyDescriptor>();
            var queryPtr = Marshal.AllocHGlobal(querySize);
            var resultPtr = Marshal.AllocHGlobal(resultSize);
            try
            {
                Marshal.StructureToPtr(query, queryPtr, false);
                var ok = NativeMethods.DeviceIoControl(handle, NativeMethods.IoctlStorageQueryProperty,
                    queryPtr, (uint)querySize, resultPtr, (uint)resultSize, out _, IntPtr.Zero);
                if (!ok) return false;
                var descriptor = Marshal.PtrToStructure<NativeMethods.DeviceSeekPenaltyDescriptor>(resultPtr);
                var spinning = descriptor.IncursSeekPenalty;
                FileLog.Write($"Unidad {root}: {(spinning ? "disco mecánico" : "SSD/NVMe")} (penalización por búsqueda = {spinning}).");
                return spinning;
            }
            finally
            {
                Marshal.FreeHGlobal(queryPtr);
                Marshal.FreeHGlobal(resultPtr);
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

}

internal static class NativeMethods
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetDiskFreeSpaceExW")]
    public static extern bool GetDiskFreeSpaceExW(string directorio, out ulong libreParaUsuario,
        out ulong total, out ulong libreTotal);

    public const uint GenericRead = 0x80000000;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern uint GetFinalPathNameByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle hFile,
        System.Text.StringBuilder lpszFilePath, uint cchFilePath, uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool GetVolumePathNameW(string lpszFileName, System.Text.StringBuilder lpszVolumePathName,
        uint cchBufferLength);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool GetVolumeNameForVolumeMountPointW(string lpszVolumeMountPoint,
        System.Text.StringBuilder lpszVolumeName, uint cchBufferLength);
    public const uint FileShareAll = 0x00000007;
    public const uint OpenExisting = 3;
    public const uint FileFlagBackupSemantics = 0x02000000;
    public const uint FileFlagSequentialScan = 0x08000000;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess,
        uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll")]
    public static extern IntPtr GetCurrentProcess();

    /// <summary>Renombrado de Windows: mueve dentro del mismo disco sin copiar nada.</summary>
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool MoveFileExW(string existingFileName, string? newFileName, int flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle hFile, out ByHandleFileInformation info);

    [StructLayout(LayoutKind.Sequential)]
    public struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public uint CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh, FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh, FileIndexLow;
    }

    // ── Saber si una unidad es mecánica o de estado sólido ──────────────────────────
    public const uint IoctlStorageQueryProperty = 0x002D1400;
    public const uint StorageDeviceSeekPenaltyProperty = 7;
    public const uint StorageDeviceProperty = 0;
    public const int BusTypeUsb = 7;
    public const uint PropertyStandardQuery = 0;

    [StructLayout(LayoutKind.Sequential)]
    public struct StoragePropertyQuery
    {
        public uint PropertyId;
        public uint QueryType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1)]
        public byte[] AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceSeekPenaltyDescriptor
    {
        public uint Version;
        public uint Size;
        [MarshalAs(UnmanagedType.U1)]
        public bool IncursSeekPenalty;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle device, uint controlCode,
        IntPtr inBuffer, uint inBufferSize, IntPtr outBuffer, uint outBufferSize,
        out uint bytesReturned, IntPtr overlapped);

    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool LookupPrivilegeValueW(string? systemName, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges,
        ref TokenPrivileges newState, uint bufferLength, IntPtr previousState, IntPtr returnLength);

    public enum CopyProgressResult : uint
    {
        Continue = 0,
        Cancel = 1,
        Stop = 2,
        Quiet = 3
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate CopyProgressResult CopyProgressRoutine(long totalFileSize, long totalBytesTransferred,
        long streamSize, long streamBytesTransferred, uint streamNumber, CopyProgressResult callbackReason,
        IntPtr sourceFile, IntPtr destinationFile, IntPtr data);

    /// <summary>COPY_FILE_NO_BUFFERING: sin caché de páginas de Windows (3.2.6).</summary>
    public const uint CopyFileNoBuffering = 0x00001000;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool CopyFileExW(string existingFileName, string newFileName, CopyProgressRoutine progressRoutine,
        IntPtr data, IntPtr cancel, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    public struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public Luid Luid;
        public uint Attributes;
    }
}

/// <summary>
/// Comprobación al escribir: la carpeta donde se va a escribir tiene que seguir dentro de la raíz del
/// destino elegido, aunque una subcarpeta sea una unión o un enlace a otro sitio. Se cachea unos segundos
/// para no resolver la misma carpeta miles de veces, pero un cambio después de confirmar se ve enseguida.
/// </summary>
internal static class DestinoSeguro
{
    private static readonly ConcurrentDictionary<string, (bool Ok, long Hasta)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static void Asegurar(string raiz, string carpeta)
    {
        if (string.IsNullOrEmpty(raiz) || string.IsNullOrEmpty(carpeta)) return;
        var clave = raiz + "\n" + carpeta;
        var ahora = Environment.TickCount64;
        bool ok;
        if (Cache.TryGetValue(clave, out var guardado) && guardado.Hasta > ahora)
        {
            ok = guardado.Ok;
        }
        else
        {
            ok = RutasProtegidas.EstaDentroDeRaiz(carpeta, raiz);
            if (Cache.Count > 20000) Cache.Clear();
            Cache[clave] = (ok, ahora + 5000);
        }
        if (!ok)
            throw new IOException("La carpeta de destino «" + carpeta + "» sale del destino elegido «" + raiz +
                                  "» (es una unión o un enlace a otra carpeta). No se copia nada ahí.");
    }
}

/// <summary>Activa privilegios de copia de seguridad para poder leer archivos protegidos o en uso.</summary>
public static class Privileges
{
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;
    private const uint SePrivilegeEnabled = 0x0002;

    public static void EnableBackupPrivileges()
    {
        Enable("SeBackupPrivilege");
        Enable("SeRestorePrivilege");
    }

    private static void Enable(string name)
    {
        var token = IntPtr.Zero;
        try
        {
            if (!NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out token))
                return;
            if (!NativeMethods.LookupPrivilegeValueW(null, name, out var luid)) return;
            var privileges = new NativeMethods.TokenPrivileges
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = SePrivilegeEnabled
            };
            NativeMethods.AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        finally
        {
            if (token != IntPtr.Zero) NativeMethods.CloseHandle(token);
        }
    }
}

public static class ShellFile
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT operation);

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    // REVISIÓN 3.1.2 (P1-4): si el elemento no se puede enviar a la Papelera, Windows AVISA antes de borrarlo
    // para siempre (en vez de hacerlo en silencio).
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    /// <summary>
    /// REVISIÓN 3.1.2 (P1-4): éxito de enviar a la Papelera SOLO si Windows devuelve 0, NO se abortó la
    /// operación (fAnyOperationsAborted) y el origen YA NO existe. Pura, para la prueba de regresión.
    /// </summary>
    internal static bool ResultadoPapelera(int codigo, int operacionAbortada, bool origenSigueExistiendo)
        => codigo == 0 && operacionAbortada == 0 && !origenSigueExistiendo;

    /// <summary>
    /// Envía un elemento a la Papelera. Devuelve true SOLO si Windows lo confirma y el origen ya no existe.
    /// AUDITORÍA 3.1.3 (P2 14): los FLAGS NO CAMBIAN (no verificados en Windows; ver SECURITY/CHANGELOG). Lo que sí
    /// se corrige: la ruta se normaliza a completa (SHFileOperation no acepta relativas), y cada fallo queda
    /// registrado con su código y si la operación se abortó, en vez de un «false» mudo.
    /// </summary>
    public static bool Recycle(string path)
    {
        try
        {
            var completa = Path.GetFullPath(path);
            var operation = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                // pFrom exige DOBLE terminador nulo (un solo «\0» puede leer basura tras la ruta).
                pFrom = completa + "\0\0",
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING
            };
            var codigo = SHFileOperation(ref operation);
            var sigue = File.Exists(completa) || Directory.Exists(completa);
            var ok = ResultadoPapelera(codigo, operation.fAnyOperationsAborted, sigue);
            if (!ok)
                FileLog.Write($"Papelera: no enviado ({completa}): código {codigo}, abortada {operation.fAnyOperationsAborted}, sigue en su origen {sigue}.");
            return ok;
        }
        catch (Exception ex)
        {
            FileLog.Write("Papelera: error al enviar «" + path + "»: " + ex.Message);
            return false;
        }
    }
}
