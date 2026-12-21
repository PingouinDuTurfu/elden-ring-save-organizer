using System.Text.Json.Serialization;

namespace EldenRingSaveOrganizer.Core;

public enum SaveKind
{
    /// <summary>Save créée par toi (raccourci ou bouton).</summary>
    Manual,
    /// <summary>Copie automatique de ta partie principale, faite avant de charger une save.</summary>
    MainRunBackup,
    /// <summary>Copie automatique d'une partie d'entraînement (une save chargée puis jouée), faite avant un autre chargement.</summary>
    PracticeBackup,
    /// <summary>Copie faite au tout premier lancement du logiciel.</summary>
    Initial,
}

public sealed class SaveEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Notes { get; set; } = "";
    public SaveKind Kind { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    public bool HasBak { get; set; }
    /// <summary>Save dont celle-ci est issue (null = racine). Sert à dessiner les branches.</summary>
    public string? ParentId { get; set; }
    /// <summary>True si cet état appartient à la partie principale (et non à une branche d'entraînement).</summary>
    public bool OnMainLine { get; set; }
    /// <summary>Partie (run) à laquelle appartient cette save.</summary>
    public string RunId { get; set; } = "";
    /// <summary>Personnages présents dans le fichier au moment de la copie (lus dans la save).</summary>
    public List<CharacterInfo> Characters { get; set; } = [];
    /// <summary>False si le fichier archivé n'a pas passé la vérification des checksums (conservé quand même).</summary>
    public bool IsValid { get; set; } = true;

    [JsonIgnore] public string DirectoryPath { get; set; } = "";

    [JsonIgnore]
    public bool IsAutomatic => Kind != SaveKind.Manual;

    [JsonIgnore]
    public string KindLabel => Kind switch
    {
        SaveKind.Manual => "Save",
        SaveKind.MainRunBackup => "Partie principale (auto)",
        SaveKind.PracticeBackup => "Entraînement (auto)",
        SaveKind.Initial => "Copie initiale (auto)",
        _ => Kind.ToString(),
    };
}

/// <summary>
/// Une partie (run) : un personnage, sa partie principale et ses branches d'entraînement.
/// On peut en avoir plusieurs en parallèle et passer de l'une à l'autre.
/// </summary>
public sealed class RunInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime LastPlayedAt { get; set; }
    /// <summary>Emplacement de personnage suivi par cette partie (null = pas encore détecté).</summary>
    public int? CharacterSlot { get; set; }
    public string? CharacterName { get; set; }

    /// <summary>Save dont provient la partie en cours. null = la partie en cours est la partie principale.</summary>
    public string? CurrentBasedOnId { get; set; }
    /// <summary>Save rechargée par l'action « Recharger la dernière save ».</summary>
    public string? TargetSaveId { get; set; }
    /// <summary>Dernière copie de la partie principale (pour « Reprendre la partie principale »).</summary>
    public string? MainRunBackupId { get; set; }
    /// <summary>Dernier point connu de la partie en cours (parent de la prochaine save).</summary>
    public string? HeadId { get; set; }
    /// <summary>Copie faite en quittant cette partie : c'est là qu'on la reprend.</summary>
    public string? ResumeId { get; set; }

    [JsonIgnore] public bool OnMainRun => CurrentBasedOnId == null;
}

/// <summary>Personnage déjà vu dans la save du jeu (pour repérer les nouvelles parties).</summary>
public sealed class KnownCharacter
{
    public int Slot { get; set; }
    public string Name { get; set; } = "";
    public int MaxSecondsPlayed { get; set; }
}

/// <summary>État persistant de la bibliothèque.</summary>
public sealed class LibraryState
{
    /// <summary>Version du format : 2 = filiation des saves, 3 = plusieurs parties.</summary>
    public int SchemaVersion { get; set; }
    public string? ActiveRunId { get; set; }
    public List<RunInfo> Runs { get; set; } = [];
    public List<KnownCharacter> KnownCharacters { get; set; } = [];

    // Anciens champs (format ≤ 2, une seule partie) : lus pour la migration, plus écrits ensuite.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CurrentBasedOnId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? TargetSaveId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MainRunBackupId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? HeadId { get; set; }

    [JsonIgnore]
    public RunInfo? ActiveRun => Runs.FirstOrDefault(r => r.Id == ActiveRunId);
}

public sealed class SaveSnapshot
{
    public required byte[] Data { get; init; }
    public byte[]? Bak { get; init; }
    public required Sl2ValidationResult Validation { get; init; }
    public required string Sha256 { get; init; }
    public bool IsValid => Validation.IsValid;
}

public sealed class SaveOperationException(string message, Exception? inner = null) : Exception(message, inner);
