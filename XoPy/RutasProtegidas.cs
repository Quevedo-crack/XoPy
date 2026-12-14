namespace XoPy;

/// <summary>
/// Carpetas que un usuario normal NO puede escribir (Windows, Archivos de programa, ProgramData, las
/// carpetas de inicio comunes y los perfiles de OTROS usuarios). XoPy siempre corre elevado, así que
/// copiar ahí escribe con permisos de administrador y hay que pedir confirmación antes.
/// Primer paso de la protección: se decide por ruta, sin mirar los permisos reales (AccessCheck con
/// el token sin elevar queda pendiente). Ante la duda, se considera protegida.
/// </summary>
internal static class RutasProtegidas
{
    public static bool EsProtegida(string ruta)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(ruta)) return false;
            if (ruta.StartsWith(@"\\", StringComparison.Ordinal) && !ruta.StartsWith(@"\\?\", StringComparison.Ordinal))
                return false; // recursos de red: el permiso lo decide el servidor, no esta regla
            var completa = Quitar(Path.GetFullPath(ruta));

            foreach (var raiz in RaicesProtegidas())
                if (Dentro(completa, raiz)) return true;

            var usuarios = Quitar(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Users"));
            if (Dentro(completa, usuarios))
            {
                // Lo propio y el perfil público se escriben sin privilegios; el resto de perfiles, no.
                var propio = Quitar(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                var publico = Path.Combine(usuarios, "Public");
                return !Dentro(completa, propio) && !Dentro(completa, publico);
            }
            return false;
        }
        catch
        {
            return true;
        }
    }

    private static IEnumerable<string> RaicesProtegidas()
    {
        var candidatas = new[]
        {
            Environment.GetEnvironmentVariable("SystemRoot"),
            Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
            Environment.GetEnvironmentVariable("ProgramW6432"),
            Environment.GetEnvironmentVariable("ProgramData"),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        };
        foreach (var raiz in candidatas)
        {
            if (string.IsNullOrWhiteSpace(raiz)) continue;
            yield return Quitar(Path.GetFullPath(raiz));
        }
    }

    private static string Quitar(string ruta) => ruta.TrimEnd('\\');

    private static bool Dentro(string ruta, string carpeta)
    {
        if (string.IsNullOrEmpty(carpeta)) return false;
        return string.Equals(ruta, carpeta, StringComparison.OrdinalIgnoreCase)
               || ruta.StartsWith(carpeta + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
