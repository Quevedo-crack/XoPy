using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using XoPy;
using Xunit;

namespace XoPy.Tests;

/// <summary>CRC-32 «slicing-by-8»: debe dar exactamente lo mismo que la versión byte a byte.</summary>
public class Crc32Rapido
{
    private static uint Referencia(byte[] datos)
    {
        var tabla = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var v = i;
            for (var bit = 0; bit < 8; bit++) v = (v & 1) != 0 ? 0xEDB88320u ^ (v >> 1) : v >> 1;
            tabla[i] = v;
        }
        var crc = 0xFFFFFFFFu;
        foreach (var b in datos) crc = tabla[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    [Fact]
    public void VectorConocido_123456789()
    {
        var bytes = Encoding.ASCII.GetBytes("123456789");
        Assert.Equal(0xCBF43926u, Hashing.Crc32Update(0xFFFFFFFFu, bytes) ^ 0xFFFFFFFFu);
    }

    [Fact]
    public void IgualQueLaVersionBytePorByte_EnTodasLasLongitudes()
    {
        var rnd = new Random(12345);
        for (var largo = 0; largo <= 100; largo++)
        {
            var datos = new byte[largo];
            rnd.NextBytes(datos);
            Assert.Equal(Referencia(datos), Hashing.Crc32Update(0xFFFFFFFFu, datos) ^ 0xFFFFFFFFu);
        }
    }

    [Fact]
    public void IgualEnTramosConsecutivos_NoDependeDelTamanoDeBloque()
    {
        var rnd = new Random(777);
        var datos = new byte[10_007];
        rnd.NextBytes(datos);
        var entero = Hashing.Crc32Update(0xFFFFFFFFu, datos);
        var partido = 0xFFFFFFFFu;
        for (var pos = 0; pos < datos.Length; pos += 37)
            partido = Hashing.Crc32Update(partido, datos.AsSpan(pos, Math.Min(37, datos.Length - pos)));
        Assert.Equal(entero, partido);
        Assert.Equal(Referencia(datos), entero ^ 0xFFFFFFFFu);
    }

    [Fact]
    public async Task ArchivoCompleto_DaElValorEnBigEndian()
    {
        var ruta = Path.Combine(Path.GetTempPath(), "xopy-crc-" + Guid.NewGuid().ToString("N") + ".bin");
        try
        {
            await File.WriteAllBytesAsync(ruta, Encoding.ASCII.GetBytes("123456789"));
            var hash = await Hashing.ComputeAsync(VerifyAlgorithm.Crc32, ruta, CancellationToken.None);
            Assert.Equal(new byte[] { 0xCB, 0xF4, 0x39, 0x26 }, hash);
        }
        finally { try { File.Delete(ruta); } catch { } }
    }
}
