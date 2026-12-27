using System.Security.Cryptography;

namespace XoPy;

public static class Hashing
{
    // CRC-32 (IEEE, reflejado) con «slicing-by-8»: 8 tablas de 256 entradas, y 8 bytes por iteración en
    // vez de uno. Es el mismo resultado que la versión byte a byte (la prueba lo compara), más rápido.
    private static readonly uint[][] CrcTables = BuildCrcTables();

    private static uint[][] BuildCrcTables()
    {
        var tables = new uint[8][];
        tables[0] = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            tables[0][i] = value;
        }
        for (var k = 1; k < 8; k++)
        {
            tables[k] = new uint[256];
            for (var i = 0; i < 256; i++)
            {
                var previo = tables[k - 1][i];
                tables[k][i] = (previo >> 8) ^ tables[0][previo & 0xFF];
            }
        }
        return tables;
    }

    /// <summary>Actualiza un CRC-32 en curso con un bloque de datos (el valor inicial es 0xFFFFFFFF y el final se invierte).</summary>
    internal static uint Crc32Update(uint crc, ReadOnlySpan<byte> data)
    {
        var t = CrcTables;
        var i = 0;
        for (; i + 8 <= data.Length; i += 8)
        {
            var lo = crc ^ ((uint)data[i] | ((uint)data[i + 1] << 8) | ((uint)data[i + 2] << 16) | ((uint)data[i + 3] << 24));
            crc = t[7][lo & 0xFF] ^ t[6][(lo >> 8) & 0xFF] ^ t[5][(lo >> 16) & 0xFF] ^ t[4][lo >> 24]
                ^ t[3][data[i + 4]] ^ t[2][data[i + 5]] ^ t[1][data[i + 6]] ^ t[0][data[i + 7]];
        }
        for (; i < data.Length; i++)
            crc = t[0][(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    /// <summary>
    /// EL BÚFER SE AJUSTA AL ARCHIVO. Con un megabyte fijo, verificar tres mil archivos de
    /// dos kilobytes pedía (y tiraba) tres gigabytes de memoria, y el recolector de basura
    /// paraba la copia cada dos por tres: así es como copiar una carpeta con muchos
    /// archivos pequeños se volvía «un poco, parón, un poco». Además, para archivos
    /// pequeños la lectura asíncrona cuesta más de lo que ahorra, así que no se usa.
    /// </summary>
    public static async Task<byte[]> ComputeAsync(VerifyAlgorithm algorithm, string path, CancellationToken token)
    {
        long length = 0;
        try { length = new FileInfo(path).Length; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        var buffer = (int)Math.Clamp(length > 0 ? length : 64L * 1024, 4 * 1024, 1024 * 1024);
        var mode = FileOptions.SequentialScan;
        if (length > 1024 * 1024) mode |= FileOptions.Asynchronous;
        // CON FileShare.Delete. Sin él, mientras XoPy comprueba un archivo NADIE puede
        // moverlo ni borrarlo: Windows contesta «lo está usando otro programa (error 32)».
        // Es exactamente lo que pasaba al copiar un archivo y cortarlo justo después: el
        // programa que lo tenía abierto era XoPy.
        // ESTABILIDAD (auditoría C-12): el archivo puede cambiar mientras se lee (otro programa lo escribe o
        // lo sustituye). Se compara su huella (tamaño y fecha) antes y después: si cambió, el resumen no vale
        // y se lanza un error. Quien llama lo trata como fallo de la copia; en un movimiento, el origen NO se borra.
        var antes = Huella(path);
        byte[] resumen;
        await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, buffer, mode))
        {
            resumen = algorithm switch
            {
                VerifyAlgorithm.Crc32 => await Crc32Async(stream, token).ConfigureAwait(false),
                VerifyAlgorithm.Md5 => await MD5.HashDataAsync(stream, token).ConfigureAwait(false),
                VerifyAlgorithm.Sha1 => await SHA1.HashDataAsync(stream, token).ConfigureAwait(false),
                VerifyAlgorithm.Sha512 => await SHA512.HashDataAsync(stream, token).ConfigureAwait(false),
                _ => await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)
            };
        }
        if (Huella(path) != antes)
            throw new IOException("El archivo cambió mientras se verificaba; no se da por bueno: " + path);
        return resumen;
    }

    /// <summary>Tamaño y última escritura de un archivo. Si no se puede leer, una huella que nunca coincide.</summary>
    private static (long Tamano, long Escritura) Huella(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return (info.Length, info.LastWriteTimeUtc.Ticks);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return (-1, -1); }
    }

    private static async Task<byte[]> Crc32Async(Stream stream, CancellationToken token)
    {
        var size = 1024 * 1024;
        try { if (stream.CanSeek && stream.Length > 0) size = (int)Math.Clamp(stream.Length, 4 * 1024, 1024 * 1024); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(size);
        try
        {
            var crc = 0xFFFFFFFFu;
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, size), token).ConfigureAwait(false)) > 0)
                crc = Crc32Update(crc, buffer.AsSpan(0, read));
            crc ^= 0xFFFFFFFFu;
            return new[] { (byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc };
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }

    public static string ToText(VerifyAlgorithm algorithm, byte[] hash)
    {
        if (algorithm == VerifyAlgorithm.None) return string.Empty;
        return Convert.ToHexString(hash);
    }

    public static bool Equal(byte[] left, byte[] right) => CryptographicOperations.FixedTimeEquals(left, right);
}
