using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace XoPy;

/// <summary>
/// 3.1.5: MOVER DENTRO DEL MISMO DISCO LO HACE EL SISTEMA DE WINDOWS, NO XOPY.
/// Los archivos cuyo origen y destino están en el mismo volumen se entregan a SHFileOperationW (FO_MOVE, el
/// mismo copiador del Explorador). XoPy no los mueve, no los cuenta en la cola y no abre el motor: solo
/// comprueba después, con el sistema de archivos, qué ha quedado movido.
/// Lo que no encaja se devuelve al flujo normal y NO se toca aquí: otro volumen, nombres ya ocupados (ahí manda
/// la política de conflictos de XoPy), rutas demasiado largas para la API del shell y copias o carpetas.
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
    /// Mueve con el sistema de Windows los elementos de hoja que se pueden mover. Devuelve los que NO se han
    /// tratado aquí (siguen por el flujo normal). <paramref name="movidos"/> cuenta los que Windows ha dejado
    /// en su destino. Los que se intentaron y no quedaron movidos pasan a Fallido con un aviso, para que no
    /// se repitan solos con el motor de copia.
    /// </summary>
    internal static List<TransferItem> MoverEnElMismoDisco(IEnumerable<TransferItem> items, IntPtr owner, out int movidos)
    {
        movidos = 0;
        var resto = new List<TransferItem>();
        var grupos = new Dictionary<string, List<TransferItem>>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (!EsCandidato(item, out var carpeta))
            {
                resto.Add(item);
                continue;
            }
            if (!grupos.TryGetValue(carpeta, out var grupo)) grupos[carpeta] = grupo = new List<TransferItem>();
            grupo.Add(item);
        }

        foreach (var (carpeta, grupo) in grupos)
        {
            try
            {
                Directory.CreateDirectory(carpeta);
            }
            catch (Exception ex)
            {
                FileLog.Write($"Mover con Windows: no se pudo crear {carpeta} ({ex.Message}); pasa al flujo normal.");
                resto.AddRange(grupo);
                continue;
            }

            for (var inicio = 0; inicio < grupo.Count; inicio += RutasPorLlamada)
            {
                var trozo = grupo.Skip(inicio).Take(RutasPorLlamada).ToList();
                var codigo = LlamarAlShell(trozo.Select(item => item.SourcePath), carpeta, owner, out var cancelado);
                foreach (var item in trozo)
                {
                    var destino = item.DestinationPath;
                    if (!File.Exists(item.SourcePath) && File.Exists(destino))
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
                            ? "Movimiento detenido en el cuadro de Windows: este archivo no se movió."
                            : $"Windows no movió este archivo (código {codigo}).";
                        FileLog.Write($"Mover con Windows: no movido ({codigo}, cancelado={cancelado}): {item.SourcePath}");
                    }
                }
            }
        }
        FileLog.Write($"Mover con Windows (mismo disco): {movidos} archivo(s) movidos por el sistema, sin motor de XoPy.");
        return resto;
    }

    /// <summary>
    /// Un elemento es candidato si es un archivo que está en la cola para MOVER, pendiente, en el mismo
    /// volumen que su destino, con un nombre que no choca y con rutas que caben en la API del shell.
    /// </summary>
    private static bool EsCandidato(TransferItem item, out string carpeta)
    {
        carpeta = string.Empty;
        if (item.Kind != ItemKind.File || item.State != ItemState.Pending) return false;
        if ((item.RequestedOperation ?? item.Operation) != OperationType.Move) return false;
        if (string.IsNullOrWhiteSpace(item.SourcePath) || string.IsNullOrWhiteSpace(item.DestinationPath)) return false;
        if (!File.Exists(item.SourcePath)) return false;
        var destino = item.DestinationPath;
        if (destino.Length >= LimiteRuta || item.SourcePath.Length >= LimiteRuta) return false;
        if (File.Exists(destino) || Directory.Exists(destino)) return false;
        if (!string.Equals(Path.GetFileName(destino), Path.GetFileName(item.SourcePath), StringComparison.OrdinalIgnoreCase)) return false;
        if (CopyEngine.SameFilePath(item.SourcePath, destino)) return false;
        var dir = Path.GetDirectoryName(destino);
        if (string.IsNullOrEmpty(dir)) return false;
        if (!CopyEngine.SameVolume(item.SourcePath, dir)) return false;
        carpeta = dir;
        return true;
    }

    /// <summary>
    /// 3.1.5: tras mover con Windows, borra las carpetas de origen que han quedado VACÍAS. Las carpetas no son
    /// hojas de la cola, así que el motor (que es quien las limpiaba) no corre cuando todo lo ha movido Windows.
    /// Solo borra carpetas vacías; si queda algo dentro, no toca nada.
    /// </summary>
    internal static void LimpiarCarpetasOrigen(IEnumerable<TransferItem> items) => CopyEngine.CleanupMovedFolders(items);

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
