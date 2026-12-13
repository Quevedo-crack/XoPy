namespace XoPy;

/// <summary>
/// Ajustes que llegan por la línea de comandos (--overwrite, --to2, --script…) o por la tubería.
/// Valen SOLO para la copia que los pide: el archivo settings.json no cambia. Se guardan los valores
/// permanentes antes de tocarlos y se devuelven en cuanto la copia ha recogido sus opciones.
/// </summary>
public sealed partial class MainForm
{
    private sealed record RunOverrideSnapshot(
        ConflictPolicy Conflict,
        VerifyAlgorithm Verify,
        bool VerifyAfterCopy,
        bool CopyLockedFiles,
        bool ResumePartials,
        bool WriteChecksumFile,
        int SecureDeletePasses,
        List<string> ExtraDestinations);

    private RunOverrideSnapshot? _runOverridePending;

    /// <summary>Script al terminar que pidió la línea de comandos para esta ejecución (no se guarda).</summary>
    private string? _runCompletionScript;

    /// <summary>
    /// Checksums y algoritmo EFECTIVOS de la copia en curso, fijados al empezarla: el archivo de
    /// checksums se escribe al terminar, cuando ya se han devuelto los ajustes permanentes.
    /// </summary>
    private bool? _runChecksums;
    private VerifyAlgorithm? _runChecksumAlgorithm;

    private static bool HasRunOverrides(StartupRequest request) =>
        request.Conflict is not null
        || request.VerifyAlgorithm is not null
        || request.VerifyAfterCopy
        || request.CopyLockedFiles
        || !request.ResumePartials
        || request.WriteChecksumFile
        || request.SecureDeletePasses is not null
        || request.ExtraDestinations.Count > 0
        || !string.IsNullOrWhiteSpace(request.CompletionScript);

    /// <summary>
    /// Guarda los valores permanentes ANTES de aplicar los de la petición. Solo se guarda la primera
    /// vez: si ya hay una ejecución pendiente, sus valores originales son los buenos.
    /// El script al terminar solo se acepta de la línea de comandos propia, nunca de la tubería.
    /// </summary>
    private void BeginRunOverrides(StartupRequest request, bool fromPipe)
    {
        if (!HasRunOverrides(request)) return;
        _runOverridePending ??= new RunOverrideSnapshot(
            _settings.Conflict,
            _settings.Verify,
            _settings.VerifyAfterCopy,
            _settings.CopyLockedFiles,
            _settings.ResumePartials,
            _settings.WriteChecksumFile,
            _settings.SecureDeletePasses,
            new List<string>(_settings.ExtraDestinations));
        if (!fromPipe && !string.IsNullOrWhiteSpace(request.CompletionScript))
            _runCompletionScript = request.CompletionScript;
    }

    /// <summary>
    /// Devuelve los ajustes permanentes a su valor guardado. Se llama justo después de crear las
    /// opciones de la copia, que ya han recogido los valores de esta ejecución.
    /// </summary>
    private void EndRunOverrides()
    {
        var saved = _runOverridePending;
        if (saved is null) return;
        _runOverridePending = null;
        _runChecksums = _settings.WriteChecksumFile;
        _runChecksumAlgorithm = _settings.Verify;
        _settings.Conflict = saved.Conflict;
        _settings.Verify = saved.Verify;
        _settings.VerifyAfterCopy = saved.VerifyAfterCopy;
        _settings.CopyLockedFiles = saved.CopyLockedFiles;
        _settings.ResumePartials = saved.ResumePartials;
        _settings.WriteChecksumFile = saved.WriteChecksumFile;
        _settings.SecureDeletePasses = saved.SecureDeletePasses;
        _settings.ExtraDestinations = saved.ExtraDestinations;
        try { RefreshExtraDestinations(); } catch { }
    }
}
