using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace XoPy;

/// <summary>
/// 3.1.6: MOVER DENTRO DEL MISMO DISCO LO HACE EL SISTEMA DE WINDOWS, NO XOPY.
/// Los archivos y las carpetas vacías cuyo origen y destino están en el mismo volumen se entregan a
/// SHFileOperationW (FO_MOVE, el mismo copiador del Explorador). Los nombres que ya existen en el destino
/// también van a Windows: es Windows quien pregunta si reemplazar, omitir o cancelar (sin FOF_NOCONFIRMATION,
/// así que nada se sobrescribe sin confirmación).
/// XoPy no los mueve, no los cuenta en la cola y no abre el motor: solo comprueba después, con el sistema de
/// archivos, qué ha quedado movido.
/// Lo que NO se delega y sigue por el motor: otro volumen, destino que es una carpeta existente (la fusión
/// carpeta a carpeta la decide XoPy), enlaces o uniones, rutas demasiado largas para la API del shell,
/// carpetas con contenido (sus archivos ya van por separado) y los movimientos con destinos adicionales.
/// </summary>
internal static class MoverConWindows
{
    private const uint FO_MOVE = 0x0001;
    // Crea la carpeta de destino si falta sin preguntar. NO se usa FOF_ALLOWUNDO ni FOF_NOCONFIRMATION:
    // la Papelera y las confirmaciones de sobrescritura siguen siendo las de Windows.
    private const ushort FOF_NOCONFIRMMKDIR = 0x0200;
    // Límite práctico de SHFileOperation (MAX_PATH): rutas más largas no se delegan.
    private const int LimiteRuta = 240;
    private const int RutasPorLlamada = 200;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW lpFileOp);

    /// <summary>
    /// Mueve con el sistema de Windows los elementos que se pueden mover. Devuelve los que NO se han tratado
    /// aquí (siguen por el flujo normal). <paramref name="movidos"/> cuenta los que Windows ha dejado en su
    /// destino. Los que se intentaron y no quedaron movidos vuelven a la lista como PENDIENTES (en espera) con
    /// su motivo: nunca se copian ni se borran solos con el motor de XoPy.
    /// </summary>
    internal static List<TransferItem> MoverEnElMismoDisco(IEnumerable<TransferItem> items, IntPtr owner, out int movidos)
    {
        movidos = 0;
        var todos = items.ToList();
        var resto = new List<TransferItem>();
        var archivos = new List<(TransferItem Item, string Carpeta)>();
        var carpetas = new List<(TransferItem Item, string Carpeta)>();

        foreach (var item in todos)
        {
            if (!EsCandidato(item, out var carpeta))
            {
                resto.Add(item);
                continue;
            }
            if (item.Kind == ItemKind.File) archivos.Add((item, carpeta));
            else carpetas.Add((item, carpeta));
        }

        // 1) CARPETAS COMPLETAS CON CONTENIDO: una sola llamada al shell por carpeta. Windows mueve el árbol
        //    entero (sin reescribir datos). Solo si el árbol es seguro (sin enlaces, rutas que caben, hijos del
        //    mismo movimiento y mismo destino). Si no lo es, la carpeta sigue por el flujo de XoPy con su motivo.
        var enteras = new List<(TransferItem Item, string Carpeta)>();
        var vacias = new List<(TransferItem Item, string Carpeta)>();
        foreach (var carpeta in carpetas)
        {
            if (EstaVacia(carpeta.Item.SourcePath)) { vacias.Add(carpeta); continue; }
            if (ArbolMovibleEntero(carpeta.Item, todos)) enteras.Add(carpeta);
            else resto.Add(carpeta.Item);
        }
        MoverLote(enteras, owner, resto, ref movidos);

        // 2) Lo que Windows ha movido con su carpeta NO se procesa otra vez: sus hijos quedan hechos y salen de la cola.
        var raices = enteras.Select(entrada => entrada.Item)
            .Where(raiz => raiz.State == ItemState.Completed)
            .Select(raiz => RutaConBarra(raiz.SourcePath))
            .ToList();
        var dentro = new HashSet<TransferItem>(ReferenceEqualityComparer.Instance);
        if (raices.Count > 0)
        {
            foreach (var item in todos)
            {
                if (enteras.Any(entrada => ReferenceEquals(entrada.Item, item))) continue;
                if (!raices.Any(raiz => item.SourcePath.StartsWith(raiz, StringComparison.OrdinalIgnoreCase))) continue;
                item.TransferredBytes = Math.Max(0, item.SizeBytes);
                item.Error = null;
                item.State = ItemState.Completed;
                dentro.Add(item);
                movidos++;
            }
        }
        archivos = archivos.Where(entrada => !dentro.Contains(entrada.Item)).ToList();
        resto = resto.Where(item => !dentro.Contains(item)).ToList();

        // 3) Archivos sueltos y carpetas vacías (Windows, uno a uno por lote).
        MoverLote(archivos, owner, resto, ref movidos);

        // Las carpetas vacías van DESPUÉS de sus archivos: cuando Windows ha movido lo de dentro, ya están vacías.
        // Si alguna sigue con contenido, no se toca aquí.
        var vaciasListas = new List<(TransferItem Item, string Carpeta)>();
        foreach (var carpeta in vacias)
        {
            if (dentro.Contains(carpeta.Item)) continue;
            if (EstaVacia(carpeta.Item.SourcePath)) vaciasListas.Add(carpeta);
            else resto.Add(carpeta.Item);
        }
        MoverLote(vaciasListas, owner, resto, ref movidos);

        FileLog.Write($"Mover con Windows (mismo disco): {movidos} elemento(s) movidos por el sistema, sin motor de XoPy.");
        return resto;
    }

    private static string RutaConBarra(string ruta) => Path.GetFullPath(ruta).TrimEnd('\\') + "\\";

    /// <summary>
    /// ¿La carpeta y todo lo que lleva dentro se pueden mover ENTEROS con Windows? Requisitos: ningún enlace ni
    /// unión dentro del árbol (no se siguen), ninguna ruta que supere el límite de la API del shell, todos los
    /// hijos que están en la lista pidiendo MOVER a la misma carpeta de destino y pendientes, y ninguna carpeta
    /// metida dentro de sí misma.
    /// </summary>
    internal static bool ArbolMovibleEntero(TransferItem raiz, IReadOnlyCollection<TransferItem> lista)
    {
        try
        {
            var origen = RutaConBarra(raiz.SourcePath);
            var destino = RutaConBarra(raiz.DestinationPath);
            if (EstaDentro(destino, origen)) return false;

            // Hijos que la lista lleva: deben ser del mismo movimiento y del mismo destino.
            foreach (var hijo in lista)
            {
                if (ReferenceEquals(hijo, raiz)) continue;
                if (!hijo.SourcePath.StartsWith(origen, StringComparison.OrdinalIgnoreCase)) continue;
                if ((hijo.RequestedOperation ?? hijo.Operation) != OperationType.Move) return false;
                if (hijo.State != ItemState.Pending) return false;
                if (string.IsNullOrEmpty(hijo.DestinationPath)
                    || !hijo.DestinationPath.StartsWith(destino, StringComparison.OrdinalIgnoreCase)) return false;
            }

            // Árbol real: ni enlaces ni rutas demasiado largas (ni en origen ni en destino).
            var pendientes = new Stack<string>();
            pendientes.Push(origen);
            while (pendientes.Count > 0)
            {
                var carpeta = pendientes.Pop();
                foreach (var entrada in new DirectoryInfo(carpeta).EnumerateFileSystemInfos())
                {
                    if ((entrada.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                    var ruta = entrada.FullName;
                    var rutaDestino = destino + ruta.Substring(origen.Length);
                    if (ruta.Length >= LimiteRuta || rutaDestino.Length >= LimiteRuta) return false;
                    if (entrada is DirectoryInfo) pendientes.Push(ruta);
                }
            }
            return true;
        }
        catch (Exception errorIgnorado)
        {
            Ignorados.Registrar(errorIgnorado);
            return false;
        }
    }

    /// <summary>
    /// Un elemento es candidato si es un archivo (o una carpeta vacía) que está en la cola para MOVER, pendiente,
    /// en el mismo volumen que su destino, con el mismo nombre en el destino y rutas que caben en la API del shell.
    /// NO mira si el nombre ya existe en el destino: eso lo decide Windows al mover.
    /// </summary>
    internal static bool EsCandidato(TransferItem item, out string carpeta)
    {
        carpeta = string.Empty;
        if (item.State != ItemState.Pending) return false;
        // 3.2.0: una carpeta raíz (ItemKind.Folder) también es candidata: se mueve entera con su árbol.
        if (item.Kind != ItemKind.File && item.Kind != ItemKind.DirectoryEntry && item.Kind != ItemKind.Folder) return false;
        if ((item.RequestedOperation ?? item.Operation) != OperationType.Move) return false;

        var origen = item.SourcePath;
        var destino = item.DestinationPath;
        if (string.IsNullOrWhiteSpace(origen) || string.IsNullOrWhiteSpace(destino)) return false;

        var esArchivo = item.Kind == ItemKind.File;
        if (esArchivo ? !File.Exists(origen) : !Directory.Exists(origen)) return false;
        // Enlaces y uniones: no se delegan (el motor los trata con su política).
        try
        {
            var atributos = esArchivo ? File.GetAttributes(origen) : new DirectoryInfo(origen).Attributes;
            if ((atributos & FileAttributes.ReparsePoint) != 0) return false;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }

        if (origen.Length >= LimiteRuta || destino.Length >= LimiteRuta) return false;
        // Si el destino es una carpeta que ya existe, la fusión la decide XoPy, no el shell.
        if (Directory.Exists(destino)) return false;
        if (!esArchivo && File.Exists(destino)) return false;
        if (!string.Equals(Path.GetFileName(destino), Path.GetFileName(origen), StringComparison.OrdinalIgnoreCase)) return false;
        if (CopyEngine.SameFilePath(origen, destino)) return false;
        if (!esArchivo && EstaDentro(destino, origen)) return false;

        var dir = Path.GetDirectoryName(destino);
        if (string.IsNullOrEmpty(dir)) return false;
        // 3.2.0: la subcarpeta de destino puede no existir aún. El volumen se mira en el ancestro que SÍ existe
        // (antes, una carpeta nueva daba «otro volumen» y el elemento se devolvía al motor de XoPy).
        var ancestro = dir;
        while (!string.IsNullOrEmpty(ancestro) && !Directory.Exists(ancestro)) ancestro = Path.GetDirectoryName(ancestro);
        if (string.IsNullOrEmpty(ancestro)) return false;
        if (!CopyEngine.SameVolume(origen, ancestro)) return false;
        carpeta = dir;
        return true;
    }

    /// <summary>
    /// Tras mover con Windows, borra las carpetas de origen que han quedado VACÍAS. Las carpetas no son hojas
    /// de la cola, así que el motor (que es quien las limpiaba) no corre cuando todo lo ha movido Windows.
    /// Solo borra carpetas vacías; si queda algo dentro, no toca nada.
    /// </summary>
    internal static void LimpiarCarpetasOrigen(IEnumerable<TransferItem> items) => CopyEngine.CleanupMovedFolders(items);

    private static void MoverLote(List<(TransferItem Item, string Carpeta)> lote, IntPtr owner, List<TransferItem> resto, ref int movidos)
    {
        foreach (var grupo in lote.GroupBy(entrada => entrada.Carpeta, StringComparer.OrdinalIgnoreCase))
        {
            var carpeta = grupo.Key;
            var items = grupo.Select(entrada => entrada.Item).ToList();
            try
            {
                Directory.CreateDirectory(carpeta);
            }
            catch (Exception ex)
            {
                FileLog.Write($"Mover con Windows: no se pudo crear {carpeta} ({ex.Message}); pasa al flujo normal.");
                resto.AddRange(items);
                continue;
            }

            for (var inicio = 0; inicio < items.Count; inicio += RutasPorLlamada)
            {
                var trozo = items.Skip(inicio).Take(RutasPorLlamada).ToList();
                var codigo = LlamarAlShell(trozo.Select(item => item.SourcePath), carpeta, owner, out var cancelado);
                foreach (var item in trozo)
                {
                    if (HaSidoMovido(item))
                    {
                        item.TransferredBytes = Math.Max(0, item.SizeBytes);
                        item.Error = null;
                        item.State = ItemState.Completed;
                        movidos++;
                    }
                    else
                    {
                        // 3.2.0: NO es un fallo de la copia. El elemento vuelve a la lista como PENDIENTE (en espera),
                        // con el motivo. Antes pasaba a «Sin copiar» en rojo y no volvía a la lista (captura 159).
                        item.State = ItemState.Pending;
                        item.Error = cancelado
                            ? "Mover en espera: se detuvo en el cuadro de Windows. Pulsa Mover de nuevo para intentarlo."
                            : $"Mover en espera: Windows no lo movió (código {codigo}). Pulsa Mover de nuevo para intentarlo.";
                        FileLog.Write($"Mover con Windows: no movido ({codigo}, cancelado={cancelado}): {item.SourcePath}");
                    }
                }
            }
        }
    }

    /// <summary>Comprueba con el sistema de archivos que el origen ha desaparecido y el destino existe.</summary>
    private static bool HaSidoMovido(TransferItem item) => item.Kind == ItemKind.File
        ? !File.Exists(item.SourcePath) && File.Exists(item.DestinationPath)
        : !Directory.Exists(item.SourcePath) && Directory.Exists(item.DestinationPath);

    private static bool EstaVacia(string carpeta)
    {
        try { return !Directory.EnumerateFileSystemEntries(carpeta).Any(); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static bool EstaDentro(string destino, string origen)
    {
        var o = Path.GetFullPath(origen).TrimEnd('\\') + "\\";
        return Path.GetFullPath(destino).StartsWith(o, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Llama a SHFileOperationW (FO_MOVE). Devuelve el código del shell (0 = bien).</summary>
    private static int LlamarAlShell(IEnumerable<string> origenes, string carpetaDestino, IntPtr owner, out bool cancelado)
    {
        var rutas = string.Concat(origenes.Select(ruta => ruta + "\0")) + "\0";
        var op = new SHFILEOPSTRUCTW
        {
            hwnd = owner,
            wFunc = FO_MOVE,
            pFrom = rutas,
            pTo = carpetaDestino + "\0\0",
            fFlags = FOF_NOCONFIRMMKDIR,
            lpszProgressTitle = null
        };
        var codigo = SHFileOperationW(ref op);
        cancelado = op.fAnyOperationsAborted;
        return codigo;
    }
}
