using System.Text.Json;

namespace EldenRingSaveOrganizer.Core;

public enum HotkeyAction
{
    QuickSave,
    ReloadLast,
    LoadSelected,
    RestoreMainRun,
    ToggleWindow,
}

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Windows = 8,
}

public sealed class HotkeyBinding
{
    public HotkeyAction Action { get; set; }
    public HotkeyModifiers Modifiers { get; set; }
    /// <summary>Code de touche virtuelle Windows (VK_*). 0 = pas de raccourci.</summary>
    public int VirtualKey { get; set; }

    public bool IsBound => VirtualKey != 0;

    public static string ActionLabel(HotkeyAction action) => action switch
    {
        HotkeyAction.QuickSave => "Sauvegarder maintenant",
        HotkeyAction.ReloadLast => "Recharger la dernière save",
        HotkeyAction.LoadSelected => "Charger la save sélectionnée",
        HotkeyAction.RestoreMainRun => "Reprendre la partie principale",
        HotkeyAction.ToggleWindow => "Afficher / cacher la fenêtre",
        _ => action.ToString(),
    };
}

public sealed class OrganizerSettings
{
    public string SaveFilePath { get; set; } = "";
    public string LibraryPath { get; set; } = DefaultLibraryPath;
    public List<HotkeyBinding> Hotkeys { get; set; } = DefaultHotkeys();
    public bool PlaySounds { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool StartMinimized { get; set; }
    /// <summary>0 = on garde toutes les sauvegardes auto d'entraînement.</summary>
    public int MaxPracticeBackups { get; set; }

    public static string DefaultLibraryPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "EldenRingSaveOrganizer");

    // VK_F5 = 0x74, VK_F8 = 0x77, VK_F9 = 0x78
    public static List<HotkeyBinding> DefaultHotkeys() =>
    [
        new() { Action = HotkeyAction.QuickSave, Modifiers = HotkeyModifiers.Control, VirtualKey = 0x74 },
        new() { Action = HotkeyAction.ReloadLast, Modifiers = HotkeyModifiers.Control, VirtualKey = 0x78 },
        new() { Action = HotkeyAction.LoadSelected },
        new() { Action = HotkeyAction.RestoreMainRun, Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift, VirtualKey = 0x78 },
        new() { Action = HotkeyAction.ToggleWindow, Modifiers = HotkeyModifiers.Control, VirtualKey = 0x77 },
    ];

    /// <summary>Complète la liste avec les actions absentes (ex. ajoutées dans une nouvelle version).</summary>
    public void Normalize()
    {
        Hotkeys ??= [];
        Hotkeys = Hotkeys.GroupBy(h => h.Action).Select(g => g.First()).ToList();
        foreach (var action in Enum.GetValues<HotkeyAction>())
            if (Hotkeys.All(h => h.Action != action))
                Hotkeys.Add(new HotkeyBinding { Action = action });
        Hotkeys = Hotkeys.OrderBy(h => h.Action).ToList();
        if (string.IsNullOrWhiteSpace(LibraryPath)) LibraryPath = DefaultLibraryPath;
        if (MaxPracticeBackups < 0) MaxPracticeBackups = 0;
    }

    /// <summary>Renvoie les raccourcis utilisés par plusieurs actions.</summary>
    public IEnumerable<string> FindConflicts() =>
        Hotkeys.Where(h => h.IsBound)
            .GroupBy(h => (h.Modifiers, h.VirtualKey))
            .Where(g => g.Count() > 1)
            .Select(g => string.Join(" / ", g.Select(h => HotkeyBinding.ActionLabel(h.Action))));
}

public static class SettingsStore
{
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EldenRingSaveOrganizer", "settings.json");

    public static OrganizerSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        OrganizerSettings settings;
        try
        {
            settings = File.Exists(path)
                ? JsonSerializer.Deserialize<OrganizerSettings>(File.ReadAllText(path), SaveLibrary.Json) ?? new()
                : new();
        }
        catch (JsonException)
        {
            // Fichier illisible : on le garde de côté plutôt que de l'écraser.
            File.Copy(path, path + $".broken-{DateTime.Now:yyyyMMddHHmmss}", true);
            settings = new();
        }
        settings.Normalize();
        return settings;
    }

    public static void Save(OrganizerSettings settings, string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, SaveLibrary.Json));
        File.Move(tmp, path, overwrite: true);
    }
}
