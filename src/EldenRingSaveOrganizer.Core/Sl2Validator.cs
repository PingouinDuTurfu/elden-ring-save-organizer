using System.Buffers.Binary;
using System.Security.Cryptography;

namespace EldenRingSaveOrganizer.Core;

public sealed record Sl2ValidationResult(bool IsValid, string? Error, int EntryCount)
{
    public static Sl2ValidationResult Ok(int count) => new(true, null, count);
    public static Sl2ValidationResult Fail(string error) => new(false, error, 0);
}

/// <summary>
/// Vérifie l'intégrité d'un fichier ER0000.sl2 (conteneur BND4).
/// Chaque entrée commence par le MD5 (16 octets) du reste de ses données :
/// si tous les MD5 concordent, le fichier est complet et cohérent
/// (il n'a pas été lu pendant que le jeu l'écrivait).
/// </summary>
public static class Sl2Validator
{
    private const int HeaderSize = 0x40;
    private const int ChecksumSize = 16;

    public static Sl2ValidationResult Validate(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize)
            return Sl2ValidationResult.Fail("Fichier trop petit.");
        if (!data[..4].SequenceEqual("BND4"u8))
            return Sl2ValidationResult.Fail("Ce n'est pas un fichier de save Elden Ring (en-tête BND4 absent).");

        int count = BinaryPrimitives.ReadInt32LittleEndian(data[0x0C..]);
        if (count is <= 0 or > 256)
            return Sl2ValidationResult.Fail($"Nombre d'entrées invalide ({count}).");

        long entryHeaderSize = BinaryPrimitives.ReadInt64LittleEndian(data[0x20..]);
        if (entryHeaderSize is < 0x18 or > 0x100)
            return Sl2ValidationResult.Fail("Taille d'en-tête d'entrée invalide.");

        long tableEnd = HeaderSize + count * entryHeaderSize;
        if (tableEnd > data.Length)
            return Sl2ValidationResult.Fail("Table des entrées tronquée.");

        Span<byte> hash = stackalloc byte[ChecksumSize];
        for (int i = 0; i < count; i++)
        {
            var header = data.Slice((int)(HeaderSize + i * entryHeaderSize), (int)entryHeaderSize);
            long size = BinaryPrimitives.ReadInt64LittleEndian(header[0x08..]);
            long offset = BinaryPrimitives.ReadUInt32LittleEndian(header[0x10..]);

            if (size < ChecksumSize || offset < tableEnd || offset + size > data.Length)
                return Sl2ValidationResult.Fail($"Entrée {i} hors limites (fichier tronqué ?).");

            var entry = data.Slice((int)offset, (int)size);
            MD5.HashData(entry[ChecksumSize..], hash);
            if (!hash.SequenceEqual(entry[..ChecksumSize]))
                return Sl2ValidationResult.Fail($"Checksum invalide pour l'entrée {i} (fichier en cours d'écriture ou corrompu).");
        }

        return Sl2ValidationResult.Ok(count);
    }
}
