#if XOPY_AUTOPRUEBAS
using System.Diagnostics;
using System.Security.Cryptography;

namespace XoPy;

/// <summary>
/// Prueba de seguridad de datos del motor de copia (--self-test-motor &lt;informe&gt;).
/// No abre ventana: escribe en el informe una línea «caso=OK» o «caso=FALLO» por cada comprobación.
/// Cubre: copia normal, cancelar un «sobrescribir» sin perder el destino anterior, trozos de OTRO
/// origen que no se deben reanudar, mover o copiar a una unión que apunta al mismo archivo, y dos
/// elementos con el mismo destino.
/// </summary>
internal static class CopyEngineSelfTest
{
    private const int TimeoutMs = 240_000;

    public static int Run(string reportPath)
    {
        var report = new List<string>();
        var ok = true;
        var root = Path.Combine(Path.GetTempPath(), "xopy-motor-" + Guid.NewGuid().ToString("N")[..8]);

        void Check(string name, bool condition, string detail)
        {
            report.Add(name + "=" + (condition ? "OK" : "FALLO"));
            if (condition) return;
            ok = false;
            report.Add("error=" + name + (detail.Length > 0 ? ": " + detail : string.Empty));
        }

        try
        {
            Directory.CreateDirectory(root);
            Normal(root, Check);
            CancelKeepsOld(root, CopyEngineKind.Native, 64L << 20, 8L << 20, Check);
            CancelKeepsOld(root, CopyEngineKind.Managed, 64L << 20, 8L << 20, Check);
            CancelKeepsOld(root, CopyEngineKind.Robocopy, 1L << 30, 0, Check);
            ForeignPartial(root, Check);
            RecognizedPartial(root, Check);
            AliasSameFile(root, Check);
            SameTarget(root, CopyEngineKind.Native, Check);
            SameTarget(root, CopyEngineKind.Managed, Check);
            QuotedArguments(Check);
        }
        catch (Exception ex)
        {
            ok = false;
            report.Add("excepcion=" + ex.GetType().Name + ": " + ex.Message.Replace('\r', ' ').Replace('\n', ' '));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        report.Add("resultado=" + (ok ? "OK" : "FALLO"));
        try { File.WriteAllLines(reportPath, report); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return ok ? 0 : 1;
    }

    // ---------------------------------------------------------------- casos

    private static void Normal(string root, Action<string, bool, string> check)
    {
        var src = Path.Combine(root, "normal-origen");
        Directory.CreateDirectory(src);
        var files = new[] { ("a.bin", 5L << 20), ("b.bin", 1L << 20), ("c.bin", 300L << 10) };
        var hashes = new Dictionary<string, string>();
        foreach (var (name, size) in files)
        {
            var path = Path.Combine(src, name);
            MakeRandom(path, size);
            hashes[name] = Hash(path);
        }

        foreach (var kind in new[] { CopyEngineKind.Native, CopyEngineKind.Managed })
        {
            var dst = Path.Combine(root, "normal-" + kind);
            Directory.CreateDirectory(dst);
            var items = files.Select(f => FileItem(Path.Combine(src, f.Item1), f.Item1)).ToList();
            var started = RunEngine(items, Options(dst, ConflictPolicy.Overwrite, kind, 2), out _);
            var same = files.All(f => File.Exists(Path.Combine(dst, f.Item1)) && Hash(Path.Combine(dst, f.Item1)) == hashes[f.Item1]);
            check("copia_normal_" + kind, started && same, "los archivos no coinciden tras la copia");
        }
    }

    /// <summary>
    /// Sobrescribir y CANCELAR a mitad: el archivo que ya estaba en el destino debe quedar intacto.
    /// Antes, al cancelar, el motor borraba el destino para «limpiar» la copia a medias.
    /// </summary>
    private static void CancelKeepsOld(string root, CopyEngineKind kind, long size, long speedLimit,
        Action<string, bool, string> check)
    {
        var src = Path.Combine(root, "cancel-origen-" + kind);
        var dst = Path.Combine(root, "cancel-destino-" + kind);
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(dst);
        var origen = Path.Combine(src, "grande.bin");
        MakeRandom(origen, size);
        var viejo = Path.Combine(dst, "grande.bin");
        File.WriteAllText(viejo, "CONTENIDO ANTERIOR QUE NO DEBE PERDERSE " + new string('x', 4096));
        var antes = Hash(viejo);

        var options = Options(dst, ConflictPolicy.Overwrite, kind, 1);
        options.SpeedLimitBytesPerSecond = speedLimit;
        var engine = new CopyEngine();
        var started = engine.Start(new[] { FileItem(origen, "grande.bin") }, options);
        var until = Environment.TickCount64 + 120_000;
        while (started && engine.IsRunning && engine.DoneBytes < (2L << 20) && Environment.TickCount64 < until)
            Thread.Sleep(10);
        var copiaEnMarcha = started && engine.IsRunning;
        engine.Cancel();
        while (engine.IsRunning && Environment.TickCount64 < until + 60_000) Thread.Sleep(20);

        var intacto = File.Exists(viejo) && Hash(viejo) == antes;
        check("cancelar_conserva_destino_" + kind, copiaEnMarcha && !engine.IsRunning && intacto,
            copiaEnMarcha ? "el destino anterior se perdió o cambió" : "la copia terminó antes de cancelar (prueba no concluyente)");
    }

    /// <summary>
    /// Un «.xopy-part» de OTRO contenido (p. ej. de una copia anterior de un archivo que después
    /// cambió) no debe reanudarse: el resultado tiene que ser idéntico al origen.
    /// </summary>
    private static void ForeignPartial(string root, Action<string, bool, string> check)
    {
        foreach (var kind in new[] { CopyEngineKind.Managed, CopyEngineKind.Native })
        {
            var src = Path.Combine(root, "parcial-origen-" + kind);
            var dst = Path.Combine(root, "parcial-destino-" + kind);
            Directory.CreateDirectory(src);
            Directory.CreateDirectory(dst);
            var origen = Path.Combine(src, "r.bin");
            MakeRandom(origen, 16L << 20);
            var expected = Hash(origen);
            MakeRandom(Path.Combine(dst, ".r.bin.xopy-part"), 9L << 20);

            var options = Options(dst, ConflictPolicy.Overwrite, kind, 1);
            options.ResumePartials = true;
            var started = RunEngine(new[] { FileItem(origen, "r.bin") }, options, out _);
            var target = Path.Combine(dst, "r.bin");
            check("trozo_ajeno_no_se_reanuda_" + kind,
                started && File.Exists(target) && Hash(target) == expected,
                "el archivo final mezcla el trozo ajeno con el origen");
        }
    }

    /// <summary>
    /// Con la identidad del origen guardada (como deja una ejecución anterior) y un trozo que es el
    /// principio REAL del origen, la copia continúa desde ese trozo y el archivo final es idéntico al
    /// origen. (Desde 3.0.3 una copia reanudada se compara por hash completo, así que un trozo con
    /// bytes falsos —aunque tenga la identidad correcta— se descarta: eso lo cubre ForeignPartial.)
    /// </summary>
    private static void RecognizedPartial(string root, Action<string, bool, string> check)
    {
        var src = Path.Combine(root, "reanuda-origen");
        var dst = Path.Combine(root, "reanuda-destino");
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(dst);
        var origen = Path.Combine(src, "r.bin");
        MakeRandom(origen, 16L << 20);
        var expected = Hash(origen);
        var todo = File.ReadAllBytes(origen);
        var parcial = Path.Combine(dst, ".r.bin.xopy-part");
        File.WriteAllBytes(parcial, todo.AsSpan(0, 9 << 20).ToArray());
        var info = new FileInfo(origen);
        File.WriteAllText(parcial + ".id", info.Length + "|" + info.LastWriteTimeUtc.Ticks);

        var options = Options(dst, ConflictPolicy.Overwrite, CopyEngineKind.Managed, 1);
        options.ResumePartials = true;
        var started = RunEngine(new[] { FileItem(origen, "r.bin") }, options, out _);
        var target = Path.Combine(dst, "r.bin");
        check("trozo_propio_si_se_reanuda", started && File.Exists(target) && Hash(target) == expected,
            "con la identidad válida y el trozo correcto, el archivo final no coincide con el origen");
    }

    /// <summary>
    /// Origen y destino son el MISMO archivo visto por una unión de directorio. Mover no debe
    /// borrar el original; copiar no debe sobrescribirlo.
    /// </summary>
    private static void AliasSameFile(string root, Action<string, bool, string> check)
    {
        var real = Path.Combine(root, "union-real");
        var alias = Path.Combine(root, "union-alias");
        Directory.CreateDirectory(real);
        var c = Path.Combine(real, "c.bin");
        MakeRandom(c, 2L << 20);
        var hashC = Hash(c);
        var d = Path.Combine(real, "d.bin");
        MakeRandom(d, 2L << 20);
        var hashD = Hash(d);

        using (var mk = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{alias}\" \"{real}\"")
               { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
        {
            mk?.StandardOutput.ReadToEnd();
            mk?.WaitForExit(30_000);
        }
        var creada = Directory.Exists(alias) && File.Exists(Path.Combine(alias, "c.bin"));
        check("union_creada", creada, "no se pudo crear la unión de directorio con mklink /J");
        if (!creada) return;

        RunEngine(new[] { FileItem(c, "c.bin", OperationType.Move) }, Options(alias, ConflictPolicy.Overwrite, CopyEngineKind.Native, 1), out _);
        check("union_mover_conserva_origen", File.Exists(c) && Hash(c) == hashC,
            "al mover a una unión se perdió el original");

        RunEngine(new[] { FileItem(d, "d.bin") }, Options(alias, ConflictPolicy.Overwrite, CopyEngineKind.Native, 1), out _);
        check("union_copiar_conserva_origen", File.Exists(d) && Hash(d) == hashD,
            "al copiar a una unión se sobrescribió el original");
    }

    /// <summary>
    /// Dos elementos distintos con el mismo nombre y el mismo destino: el archivo final debe ser
    /// exactamente uno de los dos orígenes, nunca una mezcla de ambos.
    /// </summary>
    private static void SameTarget(string root, CopyEngineKind kind, Action<string, bool, string> check)
    {
        var a = Path.Combine(root, "mismo-a-" + kind);
        var b = Path.Combine(root, "mismo-b-" + kind);
        var dst = Path.Combine(root, "mismo-destino-" + kind);
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(b);
        Directory.CreateDirectory(dst);
        var pa = Path.Combine(a, "d.bin");
        var pb = Path.Combine(b, "d.bin");
        MakeRandom(pa, 8L << 20);
        var hashA = Hash(pa);
        MakeRandom(pb, 8L << 20);
        var hashB = Hash(pb);

        var started = RunEngine(new[] { FileItem(pa, "d.bin"), FileItem(pb, "d.bin") },
            Options(dst, ConflictPolicy.Overwrite, kind, 2), out _);
        var final = Path.Combine(dst, "d.bin");
        var h = File.Exists(final) ? Hash(final) : string.Empty;
        check("mismo_destino_" + kind, started && (h == hashA || h == hashB),
            "el archivo final no es igual a ninguno de los dos orígenes (mezcla)");
    }

    /// <summary>
    /// Argumentos al elevar XoPy: una ruta que termina en barra («D:\Carpeta\») debe llegar entera,
    /// sin que su comilla de cierre se escape y se pegue al argumento siguiente.
    /// </summary>
    private static void QuotedArguments(Action<string, bool, string> check)
    {
        // Ruta con barra final: las barras finales se duplican para que la comilla de cierre no se escape.
        var conBarra = Program.QuoteWindowsArgument(@"D:\Carpeta\") == "\"" + @"D:\Carpeta\\" + "\"";
        // Ruta con espacios: va entre comillas sin tocar nada más.
        var conEspacio = Program.QuoteWindowsArgument(@"D:\Mis cosas") == "\"" + @"D:\Mis cosas" + "\"";
        // Comilla interna: se escapa con una barra.
        var conComilla = Program.QuoteWindowsArgument("x\"y") == "\"x" + "\\" + "\"y\"";
        check("argumentos_elevar", conBarra && conEspacio && conComilla,
            "el escapado de rutas con barra final, espacios o comillas no coincide");
    }

    // ---------------------------------------------------------------- ayudas

    private static bool RunEngine(IEnumerable<TransferItem> items, EngineOptions options, out CopyEngine engine)
    {
        engine = new CopyEngine();
        var started = engine.Start(items, options);
        var until = Environment.TickCount64 + TimeoutMs;
        while (started && engine.IsRunning && Environment.TickCount64 < until) Thread.Sleep(20);
        return started;
    }

    private static TransferItem FileItem(string source, string relative, OperationType operation = OperationType.Copy) => new()
    {
        Kind = ItemKind.File,
        Operation = operation,
        SourcePath = source,
        RelativePath = relative,
        SizeBytes = new FileInfo(source).Length,
        State = ItemState.Pending
    };

    private static EngineOptions Options(string destination, ConflictPolicy conflict, CopyEngineKind engine, int parallelism) => new()
    {
        Destination = destination,
        Conflict = conflict,
        OnError = ErrorPolicy.Abort,
        Parallelism = parallelism,
        PreserveTimestamps = false,
        Engine = engine,
        UseRecycleBin = false
    };

    private static void MakeRandom(string path, long size)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        var buffer = new byte[1 << 20];
        var remaining = size;
        while (remaining > 0)
        {
            RandomNumberGenerator.Fill(buffer);
            var count = (int)Math.Min(buffer.Length, remaining);
            stream.Write(buffer, 0, count);
            remaining -= count;
        }
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
#endif // XOPY_AUTOPRUEBAS
