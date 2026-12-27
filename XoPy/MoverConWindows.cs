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
    /// destino. Los que se intentaron y no quedaron movidos pasan a Fallido con un aviso, para que no se
    /// repitan solos con el motor de copia.
    /// </summary>
    internal static List<TransferItem> MoverEnElMismoDisco(IEnumerable<TransferItem> items, IntPtr owner, out int movidos)
    {
        movidos = 0;
        var resto = new List<TransferItem>();
        var archivos = new List<(TransferItem Item, string Carpeta)>();
        var carpetas = new List<(TransferItem Item, string Carpeta)>();

        foreach (var item in items)
        {
            if (!EsCandidato(item, out var carpeta))
            {
                resto.Add(item);
                continue;
            }
            if (item.Kind == ItemKind.File) archivos.Add((item, carpeta));
            else carpetas.Add((item, carpeta));
        }

        MoverLote(archivos, owner, resto, ref movidos);

        // Las carpetas vacías van DESPUÉS de sus archivos: cuando Windows ha movido lo de dentro, ya están vacías.
        // Si alguna sigue con contenido, no se toca aquí.
        var vacias = new List<(TransferItem Item, string Carpeta)>();
        foreach (var carpeta in carpetas)
        {
            if (EstaVacia(carpeta.Item.SourcePath)) vacias.Add(carpeta);
            else resto.Add(carpeta.Item);
        }
        MoverLote(vacias, owner, resto, ref movidos);

        FileLog.Write($"Mover con Windows (mismo disco): {movidos} elemento(s) movidos por el sistema, sin motor de XoPy.");
        return resto;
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
        if (item.Kind != ItemKind.File && item.Kind != ItemKind.DirectoryEntry) return false;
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
        if (!CopyEngine.SameVolume(origen, dir)) return false;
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
                        item.State = ItemState.Failed;
                        item.Error = cancelado
                            ? "Movimiento detenido en el cuadro de Windows: este elemento no se movió."
                            : $"Windows no movió este elemento (código {codigo}). Si había otro con el mismo nombre, puede que se haya omitido.";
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
