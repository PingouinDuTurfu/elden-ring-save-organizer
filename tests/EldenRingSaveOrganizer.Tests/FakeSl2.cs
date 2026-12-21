using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.Tests;

/// <summary>
/// Fabrique de petits fichiers BND4 au même format que ER0000.sl2 :
/// 12 entrées, dont l'entrée 10 (USER_DATA_10) contient les résumés de personnages.
/// </summary>
internal static class FakeSl2
{
    private const int Entries = 12, EntrySize = 64, ProfileSize = 0x4000;

    public static byte[] Create(byte seed, params CharacterInfo[] characters)
    {
        const int header = 0x40, entryHeader = 0x20;
        int dataStart = header + Entries * entryHeader;
        int SizeOf(int i) => i == 10 ? ProfileSize : EntrySize;
        int total = dataStart + Enumerable.Range(0, Entries).Sum(SizeOf);

        var file = new byte[total];
        "BND4"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x0C), Entries);
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(0x10), header);
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(0x20), entryHeader);
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(0x28), dataStart);

        int offset = dataStart;
        for (int i = 0; i < Entries; i++)
        {
            int size = SizeOf(i);
            var h = file.AsSpan(header + i * entryHeader);
            BinaryPrimitives.WriteInt32LittleEndian(h, 0x50);
            BinaryPrimitives.WriteInt64LittleEndian(h[0x08..], size);
            BinaryPrimitives.WriteUInt32LittleEndian(h[0x10..], (uint)offset);

            var entry = file.AsSpan(offset, size);
            if (i == 10)
            {
                foreach (var c in characters)
                {
                    entry[0x1964 + c.Slot] = 1;
                    var s = entry.Slice(0x196E + c.Slot * 0x24C);
                    Encoding.Unicode.GetBytes(c.Name).CopyTo(s);
                    BinaryPrimitives.WriteInt32LittleEndian(s[0x22..], c.Level);
                    BinaryPrimitives.WriteInt32LittleEndian(s[0x26..], c.SecondsPlayed);
                }
                entry[16] = seed;
            }
            else
            {
                for (int b = 16; b < size; b++) entry[b] = (byte)(seed + i + b);
            }
            MD5.HashData(entry[16..]).CopyTo(entry);
            offset += size;
        }
        return file;
    }
}
