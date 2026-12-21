using System.Text.RegularExpressions;

namespace EldenRingSaveOrganizer.Core;

public sealed record OrganizerStatus(
    RunInfo Run,
    IReadOnlyList<RunInfo> Runs,
    bool OnMainRun,
    SaveEntry? CurrentBasedOn,
    SaveEntry? Target,
    SaveEntry? MainRunBackup,
    string? HeadId);

public sealed record LoadResult(SaveEntry Loaded, SaveEntry? Archived, bool ArchivedWasExisting);

public sealed record SwitchResult(RunInfo Run, SaveEntry Resumed, SaveEntry? Archived);

/// <summary>
/// Règle de base : la partie en cours n'est JAMAIS remplacée sans avoir d'abord été copiée
/// (et vérifiée) dans la bibliothèque. Si la copie échoue, rien n'est remplacé.
///
/// La bibliothèque contient plusieurs <see cref="RunInfo">parties</see> (une par personnage).
/// Dans chaque partie, chaque save connaît sa save « parente » : on dessine ainsi un arbre
/// façon git, avec la partie principale comme branche maîtresse et une branche par save rechargée.
/// </summary>
public sealed class SaveManager
{
    public const int CurrentSchemaVersion = 3;
    private const int RestartThresholdSeconds = 300;

    private readonly object _gate = new();

    public SaveLibrary Library { get; }
    public LiveSaveFile Live { get; }
    /// <summary>Nombre max de sauvegardes auto d'entraînement gardées par partie (0 = illimité, on garde tout).</summary>
    public int MaxPracticeBackups { get; set; }

    public SaveManager(SaveLibrary library, LiveSaveFile live, int maxPracticeBackups = 0)
    {
        Library = library;
        Live = live;
        MaxPracticeBackups = maxPracticeBackups;
        lock (_gate)
        {
            MigrateLineage();
            MigrateRuns();
        }
    }

    // ================================================================= Lecture

    public OrganizerStatus GetStatus()
    {
        var state = LoadState();
        var run = state.ActiveRun!;
        return new OrganizerStatus(
            run,
            state.Runs.OrderByDescending(r => r.Id == run.Id).ThenByDescending(r => r.LastPlayedAt).ToList(),
            run.OnMainRun,
            Library.Get(run.CurrentBasedOnId),
            Library.Get(run.TargetSaveId),
            Library.Get(run.MainRunBackupId),
            Library.Get(run.HeadId)?.Id);
    }

    /// <summary>Saves de la partie <paramref name="runId"/>, de la plus récente à la plus ancienne.</summary>
    public IReadOnlyList<SaveEntry> ListRun(string runId) => Library.List().Where(e => e.RunId == runId).ToList();

    // ================================================================= Saves

    /// <summary>Au premier lancement, copie la partie en cours pour avoir un point de départ sûr.</summary>
    public SaveEntry? EnsureInitialBackup()
    {
        lock (_gate)
        {
            if (!Live.Exists || Library.List().Count > 0) return null;
            var snapshot = Live.ReadSnapshot();
            var state = LoadState();
            var run = state.ActiveRun!;
            var chars = CharacterReader.Read(snapshot.Data);
            if (run.CharacterSlot == null && chars.MaxBy(c => c.SecondsPlayed) is { } main)
                AttachCharacter(run, main);

            var entry = Library.Add(snapshot, SaveKind.Initial, "Copie initiale de la partie", ValidityNote(snapshot),
                parentId: null, onMainLine: true, runId: run.Id);
            run.HeadId = entry.Id;
            run.CurrentBasedOnId = null;
            RememberCharacters(state, chars);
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

            var state = LoadState();
            var run = state.ActiveRun!;
            name ??= $"Save {DateTime.Now:dd/MM HH:mm:ss}";
            var entry = Library.Add(snapshot, SaveKind.Manual, name, "",
                parentId: Library.Get(run.HeadId)?.Id, onMainLine: run.OnMainRun, runId: run.Id);

            run.TargetSaveId = entry.Id;
            run.HeadId = entry.Id;
            run.LastPlayedAt = DateTime.Now;
            RememberCharacters(state, entry.Characters);
            Library.SaveState(state);
            return entry;
        }
    }

    /// <summary>Remplace la partie en cours par une save (la partie en cours est copiée avant).</summary>
    public LoadResult Load(string saveId)
    {
        lock (_gate)
        {
            var state = LoadState();
            var entry = Library.Get(saveId) ?? throw new SaveOperationException("Save introuvable.");
            if (entry.RunId != state.ActiveRunId)
                throw new SaveOperationException("Cette save appartient à une autre partie : change d'abord de partie.");
            bool backToMainRun = entry.Kind is SaveKind.MainRunBackup or SaveKind.Initial;
            return LoadCore(state, entry, backToMainRun);
        }
    }

    /// <summary>Recharge la dernière save créée ou chargée.</summary>
    public LoadResult ReloadTarget()
    {
        lock (_gate)
        {
            var state = LoadState();
            var entry = Library.Get(state.ActiveRun!.TargetSaveId)
                ?? throw new SaveOperationException("Aucune save à recharger : crée ou charge d'abord une save.");
            return LoadCore(state, entry, backToMainRun: false);
        }
    }

    /// <summary>Revient à la partie principale telle qu'elle était au moment du premier chargement de save.</summary>
    public LoadResult RestoreMainRun()
    {
        lock (_gate)
        {
            var state = LoadState();
            var run = state.ActiveRun!;
            if (run.OnMainRun)
                throw new SaveOperationException("Tu es déjà sur ta partie principale.");
            var entry = Library.Get(run.MainRunBackupId)
                ?? throw new SaveOperationException("Aucune copie de la partie principale trouvée.");
            return LoadCore(state, entry, backToMainRun: true);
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

    // ================================================================= Parties

    /// <summary>
    /// Passe à une autre partie : la partie en cours est copiée (c'est là qu'on la reprendra),
    /// puis la save du jeu est remplacée par l'endroit où on avait laissé l'autre partie.
    /// </summary>
    public SwitchResult SwitchRun(string runId)
    {
        lock (_gate)
        {
            var state = LoadState();
            var current = state.ActiveRun!;
            var target = state.Runs.FirstOrDefault(r => r.Id == runId) ?? throw new SaveOperationException("Partie introuvable.");
            if (target.Id == current.Id) throw new SaveOperationException("Tu es déjà sur cette partie.");

            var resume = Library.Get(target.ResumeId) ?? ListRun(target.Id).FirstOrDefault()
                ?? throw new SaveOperationException($"La partie « {target.Name} » n'a encore aucune save : impossible de la reprendre.");
            byte[] data = Library.ReadVerified(resume);

            var (archived, _, snapshot) = ArchiveLive(state, current, $"Partie principale, avant de passer à « {target.Name} »");
            WriteLive(data, snapshot, archived);

            LeaveRun(current, archived);
            if (target.ResumeId == null)
                target.CurrentBasedOnId = resume.OnMainLine ? null : resume.Id;
            target.HeadId = resume.Id;
            target.LastPlayedAt = DateTime.Now;
            state.ActiveRunId = target.Id;
            RememberCharacters(state, CharacterReader.Read(data));
            Library.SaveState(state);
            return new SwitchResult(target, resume, archived);
        }
    }

    /// <summary>
    /// Prépare une nouvelle partie : la partie en cours est copiée et mise de côté, la save du jeu
    /// n'est pas touchée. Le personnage créé ensuite dans le jeu sera rattaché à cette nouvelle partie.
    /// </summary>
    public RunInfo StartNewRun(string? name = null)
    {
        lock (_gate)
        {
            var state = LoadState();
            var current = state.ActiveRun!;
            var (archived, _, snapshot) = ArchiveLive(state, current, "Partie principale, avant une nouvelle partie");
            LeaveRun(current, archived);

            var run = NewRun(name ?? NextRunName(state));
            state.Runs.Add(run);
            state.ActiveRunId = run.Id;
            // Les personnages déjà présents dans le fichier ne sont pas « nouveaux ».
            if (snapshot != null) RememberCharacters(state, CharacterReader.Read(snapshot.Data));
            Library.SaveState(state);
            return run;
        }
    }

    /// <summary>
    /// Personnage apparu dans la save du jeu et jamais vu jusque-là (nouvelle partie lancée dans le jeu),
    /// ou null. Ne modifie rien.
    /// </summary>
    public CharacterInfo? DetectNewCharacter(IReadOnlyList<CharacterInfo>? current = null)
    {
        current ??= CharacterReader.ReadFromFile(Live.Path);
        if (current == null) return null;
        var state = LoadState();
        foreach (var c in current)
        {
            var known = state.KnownCharacters.FirstOrDefault(k => k.Slot == c.Slot && k.Name == c.Name);
            // Inconnu, ou même nom au même emplacement mais temps de jeu revenu à zéro : partie recommencée.
            if (known == null || known.MaxSecondsPlayed - c.SecondsPlayed > RestartThresholdSeconds)
                return c;
        }
        return null;
    }

    /// <summary>
    /// Rattache un nouveau personnage : à la partie active si elle n'a pas encore de personnage
    /// (partie créée avec « Nouvelle partie »), sinon à une nouvelle partie créée pour lui.
    /// Renvoie la partie concernée et indique si elle vient d'être créée.
    /// </summary>
    public (RunInfo Run, bool Created) AdoptCharacter(CharacterInfo character)
    {
        lock (_gate)
        {
            var state = LoadState();
            var run = state.ActiveRun!;
            bool created = false;

            if (run.CharacterSlot != null)
            {
                var (archived, _, _) = ArchiveLive(state, run, $"Partie principale, avant « {character.Name} »");
                LeaveRun(run, archived);
                run = NewRun(character.Name);
                state.Runs.Add(run);
                state.ActiveRunId = run.Id;
                created = true;
            }

            AttachCharacter(run, character);
            if (!Library.List().Any(e => e.RunId == run.Id) && Live.Exists)
            {
                var snapshot = Live.ReadSnapshot();
                var entry = Library.Add(snapshot, SaveKind.Initial, "Début de la partie", ValidityNote(snapshot),
                    parentId: null, onMainLine: true, runId: run.Id);
                run.HeadId = entry.Id;
                run.CurrentBasedOnId = null;
            }
            run.LastPlayedAt = DateTime.Now;
            RememberCharacter(state, character, reset: true);
            Library.SaveState(state);
            return (run, created);
        }
    }

    /// <summary>Ne plus signaler ce personnage comme nouveau.</summary>
    public void IgnoreCharacter(CharacterInfo character)
    {
        lock (_gate)
        {
            var state = LoadState();
            RememberCharacter(state, character, reset: true);
            Library.SaveState(state);
        }
    }

    public void RenameRun(string runId, string name)
    {
        lock (_gate)
        {
            var state = LoadState();
            var run = state.Runs.FirstOrDefault(r => r.Id == runId) ?? throw new SaveOperationException("Partie introuvable.");
            run.Name = string.IsNullOrWhiteSpace(name) ? run.Name : name.Trim();
            Library.SaveState(state);
        }
    }

    /// <summary>Met toutes les saves d'une partie (autre que la partie active) à la corbeille et retire la partie.</summary>
    public int DeleteRun(string runId)
    {
        lock (_gate)
        {
            var state = LoadState();
            var run = state.Runs.FirstOrDefault(r => r.Id == runId) ?? throw new SaveOperationException("Partie introuvable.");
            if (run.Id == state.ActiveRunId)
                throw new SaveOperationException("Impossible de supprimer la partie en cours : passe d'abord à une autre partie.");
            var entries = ListRun(run.Id);
            foreach (var e in entries) Library.MoveToTrash(e);
            state.Runs.Remove(run);
            Library.SaveState(state);
            return entries.Count;
        }
    }

    // ================================================================= Cœur

    private LoadResult LoadCore(LibraryState state, SaveEntry entry, bool backToMainRun)
    {
        var run = state.ActiveRun!;
        // 1. La save à charger doit être intacte, sinon on ne touche à rien.
        byte[] data = Library.ReadVerified(entry);
        bool wasOnMainRun = run.OnMainRun;

        // 2. On met la partie en cours à l'abri. En cas d'échec : exception, rien n'est remplacé.
        var (archived, archivedWasExisting, snapshot) = ArchiveLive(state, run, $"Partie principale, avant « {entry.Name} »");

        // 3. Remplacement de la partie en cours.
        WriteLive(data, snapshot, archived);

        // 4. Mise à jour de l'état : la partie en cours repart de la save chargée.
        if (wasOnMainRun && archived != null)
            run.MainRunBackupId = archived.Id;
        run.HeadId = entry.Id;
        if (backToMainRun)
        {
            run.CurrentBasedOnId = null;
        }
        else
        {
            run.CurrentBasedOnId = entry.Id;
            run.TargetSaveId = entry.Id;
        }
        run.LastPlayedAt = DateTime.Now;
        RememberCharacters(state, CharacterReader.Read(data));
        Library.SaveState(state);

        PrunePracticeBackups(state, archived?.Id);
        return new LoadResult(entry, archived, archivedWasExisting);
    }

    /// <summary>Copie la save du jeu dans la partie <paramref name="run"/> (sauf si une copie identique existe déjà).</summary>
    private (SaveEntry? Archived, bool WasExisting, SaveSnapshot? Snapshot) ArchiveLive(LibraryState state, RunInfo run, string mainRunLabel)
    {
        if (!Live.Exists) return (null, false, null);
        var snapshot = Live.ReadSnapshot();

        // Si une save identique (sl2 ET .bak) de cette partie existe déjà, inutile de la dupliquer.
        var existing = snapshot.IsValid
            ? Library.FindAllByHash(snapshot.Sha256).FirstOrDefault(e => e.RunId == run.Id && BakIsCovered(e, snapshot))
            : null;
        if (existing != null) return (existing, true, snapshot);

        var archived = Library.Add(snapshot,
            run.OnMainRun ? SaveKind.MainRunBackup : SaveKind.PracticeBackup,
            run.OnMainRun ? mainRunLabel : $"Partie après « {Library.Get(run.CurrentBasedOnId)?.Name ?? "?"} »",
            ValidityNote(snapshot),
            parentId: Library.Get(run.HeadId)?.Id,
            onMainLine: run.OnMainRun,
            runId: run.Id);
        RememberCharacters(state, archived.Characters);
        return (archived, false, snapshot);
    }

    private void WriteLive(byte[] data, SaveSnapshot? original, SaveEntry? archived)
    {
        try
        {
            Live.Write(data);
        }
        catch (Exception e)
        {
            // On tente de remettre la partie en cours d'origine (elle est de toute façon archivée).
            if (original != null)
            {
                try { Live.Write(original.Data); } catch { }
            }
            throw new SaveOperationException(
                $"Impossible de remplacer la save du jeu ({e.Message}). Ta partie en cours est conservée" +
                (archived != null ? $" (copie : « {archived.Name} »)." : "."), e);
        }
    }

    /// <summary>On quitte <paramref name="run"/> : la copie qui vient d'être faite est l'endroit où on la reprendra.</summary>
    private static void LeaveRun(RunInfo run, SaveEntry? archived)
    {
        if (archived != null)
        {
            run.ResumeId = archived.Id;
            if (run.OnMainRun) run.MainRunBackupId = archived.Id;
        }
        run.LastPlayedAt = DateTime.Now;
    }

    /// <summary>Rattache les enfants de <paramref name="entry"/> à son parent et met à jour l'état.</summary>
    private void Detach(SaveEntry entry)
    {
        foreach (var child in Library.List().Where(e => e.ParentId == entry.Id))
        {
            child.ParentId = entry.ParentId;
            Library.Update(child);
        }
        var state = LoadState();
        foreach (var run in state.Runs)
        {
            if (run.HeadId == entry.Id) run.HeadId = entry.ParentId;
            if (run.ResumeId == entry.Id) run.ResumeId = null;
            if (run.TargetSaveId == entry.Id) run.TargetSaveId = null;
            if (run.MainRunBackupId == entry.Id) run.MainRunBackupId = null;
        }
        Library.SaveState(state);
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
        var protectedIds = state.Runs
            .SelectMany(r => new[] { r.CurrentBasedOnId, r.TargetSaveId, r.MainRunBackupId, r.HeadId, r.ResumeId })
            .ToHashSet();
        // Par partie : on garde les N plus récentes, la copie qui vient d'être faite comptant toujours parmi elles.
        var old = Library.List()
            .Where(e => e.RunId == state.ActiveRunId && e.Kind == SaveKind.PracticeBackup && !protectedIds.Contains(e.Id))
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

    // ================================================================= Personnages et parties

    private LibraryState LoadState()
    {
        var state = Library.LoadState();
        if (state.Runs.Count == 0)
        {
            var run = NewRun("Partie 1");
            state.Runs.Add(run);
            state.ActiveRunId = run.Id;
        }
        if (state.ActiveRun == null)
            state.ActiveRunId = state.Runs.OrderByDescending(r => r.LastPlayedAt).First().Id;
        return state;
    }

    private static RunInfo NewRun(string name) => new()
    {
        Id = $"run-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Random.Shared.Next(0x10000):x4}",
        Name = name,
        CreatedAt = DateTime.Now,
        LastPlayedAt = DateTime.Now,
    };

    private static string NextRunName(LibraryState state)
    {
        int n = state.Runs.Count + 1;
        while (state.Runs.Any(r => r.Name == $"Partie {n}")) n++;
        return $"Partie {n}";
    }

    private static bool IsDefaultRunName(string name) => Regex.IsMatch(name, @"^Partie \d+$");

    private static void AttachCharacter(RunInfo run, CharacterInfo c)
    {
        run.CharacterSlot = c.Slot;
        run.CharacterName = c.Name;
        if (IsDefaultRunName(run.Name) && c.Name.Length > 0) run.Name = c.Name;
    }

    private static void RememberCharacters(LibraryState state, IEnumerable<CharacterInfo> characters)
    {
        foreach (var c in characters) RememberCharacter(state, c, reset: false);
    }

    private static void RememberCharacter(LibraryState state, CharacterInfo c, bool reset)
    {
        var known = state.KnownCharacters.FirstOrDefault(k => k.Slot == c.Slot && k.Name == c.Name);
        if (known == null)
            state.KnownCharacters.Add(new KnownCharacter { Slot = c.Slot, Name = c.Name, MaxSecondsPlayed = c.SecondsPlayed });
        else
            known.MaxSecondsPlayed = reset ? c.SecondsPlayed : Math.Max(known.MaxSecondsPlayed, c.SecondsPlayed);
    }

    // ================================================================= Migrations

    /// <summary>
    /// Format 1 → 2 : bibliothèques créées avant l'arbre de branches. On reconstitue la filiation
    /// à partir des dates, des types et des noms (« Faite depuis « X » », « Partie après « X » »).
    /// </summary>
    private void MigrateLineage()
    {
        var state = Library.LoadState();
        if (state.SchemaVersion >= 2) return;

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
        state.SchemaVersion = 2;
        Library.SaveState(state);
    }

    /// <summary>Format 2 → 3 : tout ce qui existe devient la première partie, nommée d'après son personnage.</summary>
    private void MigrateRuns()
    {
        var state = Library.LoadState();
        if (state.SchemaVersion >= 3) return;

        var run = NewRun("Partie 1");
        run.CurrentBasedOnId = state.CurrentBasedOnId;
        run.TargetSaveId = state.TargetSaveId;
        run.MainRunBackupId = state.MainRunBackupId;
        run.HeadId = state.HeadId;
        state.CurrentBasedOnId = state.TargetSaveId = state.MainRunBackupId = state.HeadId = null;

        foreach (var e in Library.List())
        {
            e.RunId = run.Id;
            try { e.Characters = CharacterReader.Read(File.ReadAllBytes(Path.Combine(e.DirectoryPath, SaveLibrary.SaveFileName))); }
            catch (IOException) { }
            Library.Update(e);
        }

        var liveChars = Live.Exists ? CharacterReader.ReadFromFile(Live.Path) ?? [] : [];
        if (liveChars.MaxBy(c => c.SecondsPlayed) is { } main) AttachCharacter(run, main);
        RememberCharacters(state, liveChars);

        state.Runs.Add(run);
        state.ActiveRunId = run.Id;
        state.SchemaVersion = CurrentSchemaVersion;
        Library.SaveState(state);
    }

    private static string ValidityNote(SaveSnapshot s) =>
        s.IsValid ? "" : $"⚠ Copiée pendant une écriture du jeu, peut être incomplète ({s.Validation.Error}). Le .bak est conservé.";
}
