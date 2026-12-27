namespace XoPy;

/// <summary>
/// Ajustes que llegan por la línea de comandos (--overwrite, --to2…) o por la tubería.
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

    /// <summary>Ajustes de una sola ejecución pendientes de una lista que todavía no ha arrancado.</summary>
    private readonly Dictionary<Guid, StartupRequest> _overridesPorLista = new();

    /// <summary>
    /// Pone en _settings los ajustes de una sola ejecución de la petición (los mismos que aplica el
    /// manejador de la tubería). Lo usa la lista que los recibió, al arrancar su copia.
    /// </summary>
    private void AplicarAjustesPendientes(StartupRequest request)
    {
        if (request.Conflict is not null) _settings.Conflict = request.Conflict.Value;
        if (request.VerifyAlgorithm is not null) _settings.Verify = request.VerifyAlgorithm.Value;
        if (request.VerifyAfterCopy) _settings.VerifyAfterCopy = true;
        if (request.CopyLockedFiles) _settings.CopyLockedFiles = true;
        if (!request.ResumePartials) _settings.ResumePartials = false;
        if (request.Engine is not null) _engineOverride = request.Engine.Value;
        if (request.WriteChecksumFile)
        {
            _settings.WriteChecksumFile = true;
            if (_settings.Verify == VerifyAlgorithm.None) _settings.Verify = VerifyAlgorithm.Sha256;
        }
        if (request.SecureDeletePasses is not null) _settings.SecureDeletePasses = Math.Clamp(request.SecureDeletePasses.Value, 0, 7);
        foreach (var extra in request.ExtraDestinations.Where(Directory.Exists))
            if (!_settings.ExtraDestinations.Contains(extra, StringComparer.OrdinalIgnoreCase))
                _settings.ExtraDestinations.Add(extra);
    }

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
        || request.ExtraDestinations.Count > 0;

    /// <summary>
    /// Guarda los valores permanentes ANTES de aplicar los de la petición. Solo se guarda la primera
    /// vez: si ya hay una ejecución pendiente, sus valores originales son los buenos.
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
        ApplyRunOverrideSnapshot(saved);
        try { RefreshExtraDestinations(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>Pone en _settings los valores de la foto (copiando la lista de destinos, sin compartirla).</summary>
    private void ApplyRunOverrideSnapshot(RunOverrideSnapshot s)
    {
        _settings.Conflict = s.Conflict;
        _settings.Verify = s.Verify;
        _settings.VerifyAfterCopy = s.VerifyAfterCopy;
        _settings.CopyLockedFiles = s.CopyLockedFiles;
        _settings.ResumePartials = s.ResumePartials;
        _settings.WriteChecksumFile = s.WriteChecksumFile;
        _settings.SecureDeletePasses = s.SecureDeletePasses;
        _settings.ExtraDestinations = new List<string>(s.ExtraDestinations);
    }

    /// <summary>
    /// Escribe settings.json con los valores PERMANENTES. Si hay ajustes de una sola ejecución
    /// («--overwrite», «--to2»…) pendientes de restaurar, se escriben los guardados y luego se
    /// devuelven los de la ejecución, para que nunca se queden grabados como permanentes.
    /// </summary>
    private void SaveSettingsFile()
    {
        var pending = _runOverridePending;
        if (pending is null) { _store.Save(_settings); return; }
        var current = new RunOverrideSnapshot(
            _settings.Conflict,
            _settings.Verify,
            _settings.VerifyAfterCopy,
            _settings.CopyLockedFiles,
            _settings.ResumePartials,
            _settings.WriteChecksumFile,
            _settings.SecureDeletePasses,
            new List<string>(_settings.ExtraDestinations));
        ApplyRunOverrideSnapshot(pending);
        try { _store.Save(_settings); }
        finally { ApplyRunOverrideSnapshot(current); }
    }
}
