using System.Text.RegularExpressions;

namespace EldenRingSaveOrganizer.Core;

public sealed record OrganizerStatus(
    bool OnMainRun,
    SaveEntry? CurrentBasedOn,
    SaveEntry? Target,
    SaveEntry? MainRunBackup,
    string? HeadId);

public sealed record LoadResult(SaveEntry Loaded, SaveEntry? Archived, bool ArchivedWasExisting);

/// <summary>
/// Règle de base : la partie en cours n'est JAMAIS remplacée sans avoir d'abord été copiée
/// (et vérifiée) dans la bibliothèque. Si la copie échoue, le chargement est annulé.
///
/// Chaque save connaît sa save « parente » : on peut ainsi dessiner un arbre façon git,
/// avec la partie principale comme branche maîtresse et une branche par save rechargée.
/// </summary>
public sealed class SaveManager
{
    public const int CurrentSchemaVersion = 2;

    private readonly object _gate = new();

    public SaveLibrary Library { get; }
    public LiveSaveFile Live { get; }
    /// <summary>Nombre max de sauvegardes auto d'entraînement gardées (0 = illimité, on garde tout).</summary>
    public int MaxPracticeBackups { get; set; }

    public SaveManager(SaveLibrary library, LiveSaveFile live, int maxPracticeBackups = 0)
    {
        Library = library;
        Live = live;
        MaxPracticeBackups = maxPracticeBackups;
        MigrateLineage();
    }

    public OrganizerStatus GetStatus()
    {
        var state = Library.LoadState();
        return new OrganizerStatus(
            state.CurrentBasedOnId == null,
            Library.Get(state.CurrentBasedOnId),
            Library.Get(state.TargetSaveId),
            Library.Get(state.MainRunBackupId),
            Library.Get(state.HeadId)?.Id);
    }

    /// <summary>Au premier lancement, copie la partie en cours pour avoir un point de départ sûr.</summary>
    public SaveEntry? EnsureInitialBackup()
    {
        lock (_gate)
        {
            if (!Live.Exists || Library.List().Count > 0) return null;
            var snapshot = Live.ReadSnapshot();
            var entry = Library.Add(snapshot, SaveKind.Initial, "Copie initiale de la partie", ValidityNote(snapshot),
                parentId: null, onMainLine: true);
            var state = Library.LoadState();
            state.HeadId = entry.Id;
            state.CurrentBasedOnId = null;
            state.SchemaVersion = CurrentSchemaVersion;
            Library.SaveState(state);
            return entry;
        }
    }

    /// <summary>Copie la partie en cours dans une nouvelle save. La partie en cours n'est pas touchée.</summary>
    public SaveEntry CreateSave(string? name = null)
    {
        lock (_gate)
        {
            var snapshot = Live.ReadSnapshot();
            if (!snapshot.IsValid)
                throw new SaveOperationException(
                    "Le jeu est en train d'écrire la save, ou elle est abîmée. Réessaie dans quelques secondes. (" + snapshot.Validation.Error + ")");

            var state = Library.LoadState();
            bool onMain = state.CurrentBasedOnId == null;
            name ??= $"Save {DateTime.Now:dd/MM HH:mm:ss}";
            var entry = Library.Add(snapshot, SaveKind.Manual, name, "",
                parentId: Library.Get(state.HeadId)?.Id, onMainLine: onMain);

            state.TargetSaveId = entry.Id;
            state.HeadId = entry.Id;
            Library.SaveState(state);
            return entry;
        }
    }

    /// <summary>Remplace la partie en cours par une save (la partie en cours est copiée avant).</summary>
    public LoadResult Load(string saveId)
    {
        lock (_gate)
        {
            var entry = Library.Get(saveId) ?? throw new SaveOperationException("Save introuvable.");
            bool backToMainRun = entry.Kind is SaveKind.MainRunBackup or SaveKind.Initial;
            return LoadCore(entry, backToMainRun);
        }
    }

    /// <summary>Recharge la dernière save créée ou chargée.</summary>
    public LoadResult ReloadTarget()
    {
        lock (_gate)
        {
            var state = Library.LoadState();
            var entry = Library.Get(state.TargetSaveId)
                ?? throw new SaveOperationException("Aucune save à recharger : crée ou charge d'abord une save.");
            return LoadCore(entry, backToMainRun: false);
        }
    }

    /// <summary>Revient à la partie principale telle qu'elle était au moment du premier chargement de save.</summary>
    public LoadResult RestoreMainRun()
    {
        lock (_gate)
        {
            var state = Library.LoadState();
            if (state.CurrentBasedOnId == null)
                throw new SaveOperationException("Tu es déjà sur ta partie principale.");
            var entry = Library.Get(state.MainRunBackupId)
                ?? throw new SaveOperationException("Aucune copie de la partie principale trouvée.");
            return LoadCore(entry, backToMainRun: true);
        }
    }

    /// <summary>
    /// Met une save à la corbeille du logiciel. Ses saves « enfants » sont rattachées à son parent
    /// pour que l'arbre reste cohérent.
    /// </summary>
    public void Trash(string saveId)
    {
        lock (_gate)
        {
            var entry = Library.Get(saveId) ?? throw new SaveOperationException("Save introuvable.");
            Detach(entry);
            Library.MoveToTrash(entry);
        }
    }

    private LoadResult LoadCore(SaveEntry entry, bool backToMainRun)
    {
        // 1. La save à charger doit être intacte, sinon on ne touche à rien.
        byte[] data = Library.ReadVerified(entry);

        var state = Library.LoadState();
        bool wasOnMainRun = state.CurrentBasedOnId == null;

        // 2. On met la partie en cours à l'abri. En cas d'échec : exception, rien n'est remplacé.
        SaveEntry? archived = null;
        bool archivedWasExisting = false;
        SaveSnapshot? liveSnapshot = null;
        if (Live.Exists)
        {
            liveSnapshot = Live.ReadSnapshot();
            // Si une save identique (sl2 ET .bak) existe déjà, inutile de la dupliquer : rien ne peut être perdu.
            var existing = liveSnapshot.IsValid
                ? Library.FindAllByHash(liveSnapshot.Sha256).FirstOrDefault(e => BakIsCovered(e, liveSnapshot))
                : null;
            if (existing != null)
            {
                archived = existing;
                archivedWasExisting = true;
            }
            else
            {
                archived = Library.Add(liveSnapshot,
                    wasOnMainRun ? SaveKind.MainRunBackup : SaveKind.PracticeBackup,
                    wasOnMainRun
                        ? $"Partie principale, avant « {entry.Name} »"
                        : $"Partie après « {Library.Get(state.CurrentBasedOnId)?.Name ?? "?"} »",
                    ValidityNote(liveSnapshot),
                    parentId: Library.Get(state.HeadId)?.Id,
                    onMainLine: wasOnMainRun);
            }
        }

        // 3. Remplacement de la partie en cours.
        try
        {
            Live.Write(data);
        }
        catch (Exception e)
        {
            // On tente de remettre la partie en cours d'origine (elle est de toute façon archivée).
            if (liveSnapshot != null)
            {
                try { Live.Write(liveSnapshot.Data); } catch { }
            }
            throw new SaveOperationException(
                $"Impossible de remplacer la save du jeu ({e.Message}). Ta partie en cours est conservée" +
                (archived != null ? $" (copie : « {archived.Name} »)." : "."), e);
        }

        // 4. Mise à jour de l'état : la partie en cours repart de la save chargée.
        if (wasOnMainRun && archived != null)
            state.MainRunBackupId = archived.Id;
        state.HeadId = entry.Id;
        if (backToMainRun)
        {
            state.CurrentBasedOnId = null;
        }
        else
        {
            state.CurrentBasedOnId = entry.Id;
            state.TargetSaveId = entry.Id;
        }
        Library.SaveState(state);

        PrunePracticeBackups(state, archived?.Id);
        return new LoadResult(entry, archived, archivedWasExisting);
    }

    /// <summary>Rattache les enfants de <paramref name="entry"/> à son parent et met à jour l'état.</summary>
    private void Detach(SaveEntry entry)
    {
        foreach (var child in Library.List().Where(e => e.ParentId == entry.Id))
        {
            child.ParentId = entry.ParentId;
            Library.Update(child);
        }
        var state = Library.LoadState();
        if (state.HeadId == entry.Id)
        {
            state.HeadId = entry.ParentId;
            Library.SaveState(state);
        }
    }

    /// <summary>Le .bak du jeu n'apporte rien de plus que ce que contient déjà <paramref name="existing"/>.</summary>
    private static bool BakIsCovered(SaveEntry existing, SaveSnapshot snapshot)
    {
        if (snapshot.Bak == null || snapshot.Bak.AsSpan().SequenceEqual(snapshot.Data)) return true;
        string path = Path.Combine(existing.DirectoryPath, SaveLibrary.BakFileName);
        return File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(snapshot.Bak);
    }

    private void PrunePracticeBackups(LibraryState state, string? justArchivedId)
    {
        if (MaxPracticeBackups <= 0) return;
        var protectedIds = new HashSet<string?> { state.CurrentBasedOnId, state.TargetSaveId, state.MainRunBackupId, state.HeadId };
        // On garde les N plus récentes, la copie qui vient d'être faite comptant toujours parmi elles.
        var old = Library.List()
            .Where(e => e.Kind == SaveKind.PracticeBackup && !protectedIds.Contains(e.Id))
            .OrderByDescending(e => e.Id == justArchivedId)
            .ThenByDescending(e => e.CreatedAt)
            .Skip(MaxPracticeBackups)
            .ToList();
        foreach (var e in old)
        {
            try
            {
                Detach(e);
                Library.DeletePermanently(e);
            }
            catch (IOException) { }
        }
    }

    /// <summary>
    /// Bibliothèques créées avant l'arbre de branches : on reconstitue la filiation
    /// à partir des dates, des types et des noms (« Faite depuis « X » », « Partie après « X » »).
    /// </summary>
    private void MigrateLineage()
    {
        lock (_gate)
        {
            var state = Library.LoadState();
            if (state.SchemaVersion >= CurrentSchemaVersion) return;

            SaveEntry? lastMain = null;
            var byName = new Dictionary<string, SaveEntry>();
            foreach (var e in Library.List().OrderBy(e => e.CreatedAt))
            {
                string? sourceName = null;
                if (e.Kind == SaveKind.Manual && Regex.Match(e.Notes, "^Faite depuis « (.*) »") is { Success: true } m1)
                    sourceName = m1.Groups[1].Value;
                else if (e.Kind == SaveKind.PracticeBackup && Regex.Match(e.Name, "^Partie après « (.*) »") is { Success: true } m2)
                    sourceName = m2.Groups[1].Value;

                if (e.Kind == SaveKind.PracticeBackup || sourceName != null)
                {
                    e.OnMainLine = false;
                    e.ParentId = sourceName != null && byName.TryGetValue(sourceName, out var src) ? src.Id : lastMain?.Id;
                }
                else
                {
                    e.OnMainLine = true;
                    e.ParentId = lastMain?.Id;
                    lastMain = e;
                }
                Library.Update(e);
                byName[e.Name] = e;
            }

            state.HeadId = state.CurrentBasedOnId != null && Library.Get(state.CurrentBasedOnId) != null
                ? state.CurrentBasedOnId
                : lastMain?.Id;
            state.SchemaVersion = CurrentSchemaVersion;
            Library.SaveState(state);
        }
    }

    private static string ValidityNote(SaveSnapshot s) =>
        s.IsValid ? "" : $"⚠ Copiée pendant une écriture du jeu, peut être incomplète ({s.Validation.Error}). Le .bak est conservé.";
}
