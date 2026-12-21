using System.Text.Json;
using System.Text.Json.Serialization;

namespace EldenRingSaveOrganizer.Core;

/// <summary>
/// Le répertoire du logiciel : une sous-dossier par save, contenant ER0000.sl2 (+ .bak) et meta.json.
/// <code>
/// &lt;racine&gt;/saves/&lt;id&gt;/ER0000.sl2
/// &lt;racine&gt;/saves/&lt;id&gt;/meta.json
/// &lt;racine&gt;/trash/...        (saves supprimées, récupérables)
/// &lt;racine&gt;/state.json
/// </code>
/// </summary>
public sealed class SaveLibrary
{
    public const string SaveFileName = "ER0000.sl2";
    public const string BakFileName = "ER0000.sl2.bak";
    public const string MetaFileName = "meta.json";

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string RootPath { get; }
    public string SavesPath => Path.Combine(RootPath, "saves");
    public string TrashPath => Path.Combine(RootPath, "trash");
    private string StatePath => Path.Combine(RootPath, "state.json");

    public SaveLibrary(string rootPath)
    {
        RootPath = Path.GetFullPath(rootPath);
        Directory.CreateDirectory(SavesPath);
        CleanupInterruptedWrites();
    }

    public IReadOnlyList<SaveEntry> List()
    {
        var result = new List<SaveEntry>();
        foreach (var dir in Directory.EnumerateDirectories(SavesPath))
        {
            if (Path.GetFileName(dir).StartsWith('.')) continue;
            var entry = TryReadMeta(dir);
            if (entry != null) result.Add(entry);
        }
        return result.OrderByDescending(e => e.CreatedAt).ToList();
    }

    public SaveEntry? Get(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        string dir = Path.Combine(SavesPath, id);
        return Directory.Exists(dir) ? TryReadMeta(dir) : null;
    }

    /// <summary>Saves intactes au contenu identique.</summary>
    public IEnumerable<SaveEntry> FindAllByHash(string sha256) =>
        List().Where(e => e.IsValid && e.Sha256 == sha256 && File.Exists(Path.Combine(e.DirectoryPath, SaveFileName)));

    /// <summary>
    /// Ajoute une save. Tout est écrit dans un dossier temporaire, relu et vérifié,
    /// puis le dossier est renommé : une save n'apparaît que si elle est complète.
    /// </summary>
    public SaveEntry Add(SaveSnapshot snapshot, SaveKind kind, string name, string notes = "", string? parentId = null, bool onMainLine = false, string runId = "")
    {
        var now = DateTime.Now;
        string id = $"{now:yyyyMMdd-HHmmss-fff}-{Random.Shared.Next(0x10000):x4}";
        string tmpDir = Path.Combine(SavesPath, "." + id + ".tmp");
        string finalDir = Path.Combine(SavesPath, id);

        Directory.CreateDirectory(tmpDir);
        try
        {
            string savePath = Path.Combine(tmpDir, SaveFileName);
            FileUtil.WriteDurable(savePath, snapshot.Data);
            if (FileUtil.Sha256(File.ReadAllBytes(savePath)) != snapshot.Sha256)
                throw new IOException("La copie écrite sur le disque ne correspond pas à l'original.");

            if (snapshot.Bak != null)
                FileUtil.WriteDurable(Path.Combine(tmpDir, BakFileName), snapshot.Bak);

            var entry = new SaveEntry
            {
                Id = id,
                Name = name,
                Notes = notes,
                Kind = kind,
                CreatedAt = now,
                Sha256 = snapshot.Sha256,
                SizeBytes = snapshot.Data.Length,
                HasBak = snapshot.Bak != null,
                IsValid = snapshot.IsValid,
                ParentId = parentId,
                OnMainLine = onMainLine,
                RunId = runId,
                Characters = CharacterReader.Read(snapshot.Data),
            };
            WriteMeta(tmpDir, entry);
            Directory.Move(tmpDir, finalDir);
            entry.DirectoryPath = finalDir;
            return entry;
        }
        catch
        {
            try { Directory.Delete(tmpDir, true); } catch { /* on laisse, nettoyé au prochain lancement */ }
            throw;
        }
    }

    /// <summary>Lit les données d'une save et vérifie qu'elles n'ont pas été altérées.</summary>
    public byte[] ReadVerified(SaveEntry entry)
    {
        string path = Path.Combine(entry.DirectoryPath, SaveFileName);
        if (!File.Exists(path))
            throw new SaveOperationException($"Fichier manquant dans la save « {entry.Name} ».");
        var data = File.ReadAllBytes(path);
        if (FileUtil.Sha256(data) != entry.Sha256)
            throw new SaveOperationException($"La save « {entry.Name} » a été modifiée ou est abîmée sur le disque (empreinte différente).");
        var validation = Sl2Validator.Validate(data);
        if (!validation.IsValid)
            throw new SaveOperationException($"La save « {entry.Name} » n'est pas valide : {validation.Error}");
        return data;
    }

    public void Update(SaveEntry entry) => WriteMeta(entry.DirectoryPath, entry);

    /// <summary>Déplace une save dans la corbeille du logiciel (récupérable à la main).</summary>
    internal void MoveToTrash(SaveEntry entry)
    {
        Directory.CreateDirectory(TrashPath);
        Directory.Move(entry.DirectoryPath, Path.Combine(TrashPath, entry.Id));
    }

    /// <summary>Suppression définitive (uniquement pour la limite de sauvegardes d'entraînement réglée par l'utilisateur).</summary>
    internal void DeletePermanently(SaveEntry entry) => Directory.Delete(entry.DirectoryPath, true);

    public LibraryState LoadState()
    {
        try
        {
            if (File.Exists(StatePath))
                return JsonSerializer.Deserialize<LibraryState>(File.ReadAllText(StatePath), Json) ?? new();
        }
        catch (JsonException) { }
        return new LibraryState();
    }

    public void SaveState(LibraryState state) => WriteJsonAtomic(StatePath, state);

    private static SaveEntry? TryReadMeta(string dir)
    {
        try
        {
            var entry = JsonSerializer.Deserialize<SaveEntry>(File.ReadAllText(Path.Combine(dir, MetaFileName)), Json);
            if (entry == null) return null;
            entry.Id = Path.GetFileName(dir);
            entry.DirectoryPath = dir;
            return entry;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void WriteMeta(string dir, SaveEntry entry) => WriteJsonAtomic(Path.Combine(dir, MetaFileName), entry);

    private static void WriteJsonAtomic<T>(string path, T value)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        File.Move(tmp, path, overwrite: true);
    }

    private void CleanupInterruptedWrites()
    {
        foreach (var dir in Directory.EnumerateDirectories(SavesPath, ".*.tmp"))
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
