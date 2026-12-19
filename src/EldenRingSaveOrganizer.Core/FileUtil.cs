using System.Security.Cryptography;

namespace EldenRingSaveOrganizer.Core;

internal static class FileUtil
{
    public static string Sha256(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data));

    /// <summary>Lit un fichier même s'il est ouvert par le jeu.</summary>
    public static byte[] ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[fs.Length];
        fs.ReadExactly(buffer);
        return buffer;
    }

    /// <summary>Écrit un fichier et force l'écriture sur le disque.</summary>
    public static void WriteDurable(string path, ReadOnlySpan<byte> data)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.WriteThrough);
        fs.Write(data);
        fs.Flush(true);
    }

    /// <summary>
    /// Remplace <paramref name="path"/> par <paramref name="data"/> : écriture dans un fichier temporaire
    /// puis renommage atomique. Si le renommage est impossible (fichier verrouillé), réécriture sur place.
    /// Le résultat est relu et vérifié.
    /// </summary>
    public static void ReplaceVerified(string path, byte[] data)
    {
        string tmp = path + ".eso-tmp";
        WriteDurable(tmp, data);
        try
        {
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Le jeu tient peut-être le fichier ouvert sans autoriser le renommage : on écrit dedans.
            try
            {
                using var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                fs.Write(data);
                fs.SetLength(data.Length);
                fs.Flush(true);
            }
            finally
            {
                TryDelete(tmp);
            }
        }

        var check = ReadShared(path);
        if (!check.AsSpan().SequenceEqual(data))
            throw new IOException($"Vérification après écriture échouée pour {path}.");
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* sans importance */ }
    }
}
