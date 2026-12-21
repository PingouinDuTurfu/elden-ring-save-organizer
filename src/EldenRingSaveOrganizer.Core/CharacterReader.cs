using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace EldenRingSaveOrganizer.Core;

/// <summary>Un personnage tel qu'affiché par le jeu dans « Charger une partie ».</summary>
public sealed record CharacterInfo(int Slot, string Name, int Level, int SecondsPlayed)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string PlayTime => SecondsPlayed >= 3600
        ? $"{SecondsPlayed / 3600} h {SecondsPlayed % 3600 / 60:00}"
        : $"{SecondsPlayed / 60} min";

    [System.Text.Json.Serialization.JsonIgnore]
    public string Summary => $"{Name} · Niv. {Level} · {PlayTime}";
}

/// <summary>
/// Lit les résumés de personnages stockés dans l'entrée USER_DATA_10 du ER0000.sl2
/// (celle qui sert à l'écran « Charger une partie ») :
/// 10 octets « emplacement actif » puis 10 résumés de 0x24C octets
/// (nom UTF-16 sur 0x22 octets, niveau, secondes de jeu).
/// </summary>
public static class CharacterReader
{
    public const int SlotCount = 10;
    private const int ProfileEntryIndex = 10;
    private const int ActiveFlagsOffset = 0x1964;
    private const int SummariesOffset = 0x196E;
    private const int SummarySize = 0x24C;
    private const int NameBytes = 0x22;

    /// <summary>Personnages actifs d'un fichier .sl2 complet (liste vide si le format n'est pas reconnu).</summary>
    public static List<CharacterInfo> Read(ReadOnlySpan<byte> file)
    {
        if (!TryLocateProfile(file, out int offset, out int size)) return [];
        return ParseProfile(file.Slice(offset, size));
    }

    /// <summary>Lit seulement les en-têtes et l'entrée des profils (≈ 400 Ko) : assez léger pour surveiller le jeu.</summary>
    public static List<CharacterInfo>? ReadFromFile(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = new byte[0x40 + 0x20 * (ProfileEntryIndex + 1)];
            fs.ReadExactly(header);
            if (!header.AsSpan(0, 4).SequenceEqual("BND4"u8)) return null;
            int entryHeader = (int)BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(0x20));
            if (entryHeader != 0x20) return null;
            var e = header.AsSpan(0x40 + ProfileEntryIndex * 0x20);
            long size = BinaryPrimitives.ReadInt64LittleEndian(e[0x08..]);
            long offset = BinaryPrimitives.ReadUInt32LittleEndian(e[0x10..]);
            if (size is < SummariesOffset + SummarySize * SlotCount or > 16 << 20) return null;

            var entry = new byte[size];
            fs.Seek(offset, SeekOrigin.Begin);
            fs.ReadExactly(entry);
            // Lecture tombée pendant une écriture du jeu : on ignore, on réessaiera.
            if (!MD5.HashData(entry.AsSpan(16)).AsSpan().SequenceEqual(entry.AsSpan(0, 16))) return null;
            return ParseProfile(entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool TryLocateProfile(ReadOnlySpan<byte> file, out int offset, out int size)
    {
        offset = size = 0;
        if (file.Length < 0x40 + 0x20 * (ProfileEntryIndex + 1) || !file[..4].SequenceEqual("BND4"u8)) return false;
        int count = BinaryPrimitives.ReadInt32LittleEndian(file[0x0C..]);
        if (count <= ProfileEntryIndex) return false;
        var e = file.Slice(0x40 + ProfileEntryIndex * 0x20, 0x20);
        long s = BinaryPrimitives.ReadInt64LittleEndian(e[0x08..]);
        long o = BinaryPrimitives.ReadUInt32LittleEndian(e[0x10..]);
        if (s < SummariesOffset + SummarySize * SlotCount || o + s > file.Length) return false;
        offset = (int)o;
        size = (int)s;
        return true;
    }

    private static List<CharacterInfo> ParseProfile(ReadOnlySpan<byte> entry)
    {
        var result = new List<CharacterInfo>();
        for (int slot = 0; slot < SlotCount; slot++)
        {
            if (entry[ActiveFlagsOffset + slot] != 1) continue;
            var s = entry.Slice(SummariesOffset + slot * SummarySize, SummarySize);
            string name = Encoding.Unicode.GetString(s[..NameBytes]);
            int nul = name.IndexOf('\0');
            if (nul >= 0) name = name[..nul];
            int level = BinaryPrimitives.ReadInt32LittleEndian(s[NameBytes..]);
            int seconds = BinaryPrimitives.ReadInt32LittleEndian(s[(NameBytes + 4)..]);
            result.Add(new CharacterInfo(slot, name.Trim(), level, seconds));
        }
        return result;
    }
}
