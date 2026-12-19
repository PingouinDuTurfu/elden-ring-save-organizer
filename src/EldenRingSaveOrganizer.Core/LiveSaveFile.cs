namespace EldenRingSaveOrganizer.Core;

/// <summary>Le fichier de save utilisé par le jeu (la « partie en cours »).</summary>
public sealed class LiveSaveFile(string path)
{
    public string Path { get; } = path;
    public string BakPath => Path + ".bak";
    public bool Exists => File.Exists(Path);

    /// <summary>
    /// Lit la save du jeu. Si la lecture tombe pendant une écriture du jeu (checksums faux),
    /// on réessaie. Après <paramref name="attempts"/> essais, on renvoie la dernière lecture (marquée invalide).
    /// </summary>
    public SaveSnapshot ReadSnapshot(int attempts = 12, int delayMs = 250)
    {
        if (!Exists)
            throw new SaveOperationException($"Fichier de save introuvable : {Path}");

        byte[] data = [];
        Sl2ValidationResult validation = Sl2ValidationResult.Fail("non lu");
        for (int i = 0; i < Math.Max(1, attempts); i++)
        {
            if (i > 0) Thread.Sleep(delayMs);
            try
            {
                data = FileUtil.ReadShared(Path);
            }
            catch (IOException) when (i < attempts - 1)
            {
                continue;
            }
            validation = Sl2Validator.Validate(data);
            if (validation.IsValid) break;
        }

        byte[]? bak = null;
        try { if (File.Exists(BakPath)) bak = FileUtil.ReadShared(BakPath); } catch (IOException) { }

        return new SaveSnapshot { Data = data, Bak = bak, Validation = validation, Sha256 = FileUtil.Sha256(data) };
    }

    /// <summary>Remplace la save du jeu (et son .bak, pour que le jeu ne retombe pas sur l'ancienne).</summary>
    public void Write(byte[] data)
    {
        string? dir = System.IO.Path.GetDirectoryName(Path);
        if (dir != null) Directory.CreateDirectory(dir);
        FileUtil.ReplaceVerified(Path, data);
        FileUtil.ReplaceVerified(BakPath, data);
    }

    /// <summary>Trouve ER0000.sl2 dans %APPDATA%\EldenRing\&lt;SteamID&gt;\ (le plus récent s'il y en a plusieurs).</summary>
    public static string? FindDefaultPath()
    {
        string root = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EldenRing");
        if (!Directory.Exists(root)) return null;
        return Directory.EnumerateDirectories(root)
            .Select(d => System.IO.Path.Combine(d, "ER0000.sl2"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }
}
