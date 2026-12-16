using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace ConMon.IconGenerator;

/// <summary>Writes multi-size .ico files with 32-bit RGBA PNG frames.</summary>
internal static class IcoWriter
{
    /// <param name="render">Returns straight-alpha ARGB pixels (top-down) for a size.</param>
    public static void Write(string path, IReadOnlyList<int> sizes, Func<int, int[]> render)
    {
        var frames = new List<byte[]>();
        foreach (int size in sizes) frames.Add(EncodeFrame(size, render(size)));

        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using var file = new BinaryWriter(File.Create(path));

        // ICONDIR
        file.Write((short)0);
        file.Write((short)1);
        file.Write((short)sizes.Count);

        // ICONDIRENTRY per frame
        int offset = 6 + 16 * sizes.Count;
        for (int i = 0; i < sizes.Count; i++)
        {
            file.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            file.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            file.Write((byte)0);   // palette size
            file.Write((byte)0);   // reserved
            file.Write((short)1);  // planes
            file.Write((short)32); // bits per pixel
            file.Write(frames[i].Length);
            file.Write(offset);
            offset += frames[i].Length;
        }
        foreach (byte[] frame in frames) file.Write(frame);
    }

    // Frames are stored as PNG (supported in .ico since Windows Vista): far smaller than bitmaps.
    private static byte[] EncodeFrame(int size, int[] pixels)
    {
        // Raw scanlines: filter byte 0 + RGBA per pixel.
        byte[] raw = new byte[size * (1 + size * 4)];
        int i = 0;
        for (int y = 0; y < size; y++)
        {
            raw[i++] = 0;
            for (int x = 0; x < size; x++)
            {
                int argb = pixels[y * size + x];
                raw[i++] = (byte)(argb >> 16);
                raw[i++] = (byte)(argb >> 8);
                raw[i++] = (byte)argb;
                raw[i++] = (byte)(argb >> 24);
            }
        }

        using var ms = new MemoryStream();
        ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);

        var header = new byte[13];
        PutBigEndian(header, 0, size);
        PutBigEndian(header, 4, size);
        header[8] = 8;  // bit depth
        header[9] = 6;  // colour type: RGBA
        WriteChunk(ms, "IHDR", header);
        WriteChunk(ms, "IDAT", Zlib(raw));
        WriteChunk(ms, "IEND", new byte[0]);
        return ms.ToArray();
    }

    private static byte[] Zlib(byte[] data)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(0x78);
        ms.WriteByte(0x9C);
        using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(data, 0, data.Length);

        uint a = 1, b = 0; // Adler-32
        foreach (byte d in data)
        {
            a = (a + d) % 65521;
            b = (b + a) % 65521;
        }
        var adler = new byte[4];
        PutBigEndian(adler, 0, (int)((b << 16) | a));
        ms.Write(adler, 0, 4);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        var buf = new byte[4];
        PutBigEndian(buf, 0, data.Length);
        s.Write(buf, 0, 4);

        byte[] typeAndData = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) typeAndData[i] = (byte)type[i];
        Buffer.BlockCopy(data, 0, typeAndData, 4, data.Length);
        s.Write(typeAndData, 0, typeAndData.Length);

        PutBigEndian(buf, 0, (int)Crc32(typeAndData));
        s.Write(buf, 0, 4);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc32(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte d in data) c = CrcTable[(c ^ d) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }

    private static void PutBigEndian(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }
}
