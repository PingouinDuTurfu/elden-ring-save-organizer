using System.Buffers.Binary;
using System.Security.Cryptography;

namespace EldenRingSaveOrganizer.Tests;

/// <summary>Fabrique de petits fichiers BND4 au même format que ER0000.sl2.</summary>
internal static class FakeSl2
{
    public static byte[] Create(byte seed, int entries = 3, int entrySize = 64)
    {
        const int header = 0x40, entryHeader = 0x20;
        int dataStart = header + entries * entryHeader;
        var file = new byte[dataStart + entries * entrySize];
        "BND4"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x0C), entries);
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(0x10), header);
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(0x20), entryHeader);
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(0x28), dataStart);

        for (int i = 0; i < entries; i++)
        {
            var h = file.AsSpan(header + i * entryHeader);
            int offset = dataStart + i * entrySize;
            BinaryPrimitives.WriteInt32LittleEndian(h, 0x50);
            BinaryPrimitives.WriteInt64LittleEndian(h[0x08..], entrySize);
            BinaryPrimitives.WriteUInt32LittleEndian(h[0x10..], (uint)offset);

            var entry = file.AsSpan(offset, entrySize);
            for (int b = 16; b < entrySize; b++) entry[b] = (byte)(seed + i + b);
            MD5.HashData(entry[16..]).CopyTo(entry);
        }
        return file;
    }
}
