using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.App;

/// <summary>Relie les réglages, le moteur de saves, les raccourcis et l'interface.</summary>
public sealed class AppController : IDisposable
{
    private readonly SemaphoreSlim _busy = new(1, 1);
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private DateTime _lastSeenWrite;
    private bool _polling;

    public OrganizerSettings Settings { get; private set; }
    public SaveManager? Manager { get; private set; }
    public string? ConfigurationError { get; private set; }
    public HotkeyService Hotkeys { get; } = new();
    public List<string> HotkeyErrors { get; private set; } = [];

    /// <summary>Personnages actuellement dans la save du jeu (relus à chaque écriture du jeu).</summary>
    public IReadOnlyList<CharacterInfo> LiveCharacters { get; private set; } = [];

    /// <summary>Nouveau personnage repéré dans le jeu, en attente d'une décision (créer une partie / ignorer).</summary>
    public CharacterInfo? PendingCharacter { get; private set; }

    /// <summary>Save sélectionnée dans la liste (pour l'action « Charger la save sélectionnée »).</summary>
    public string? SelectedSaveId { get; set; }

    public event Action? Changed;
    public event Action<string, string, bool>? Notified;
    public event Action? ToggleWindowRequested;

    public static bool IsGameRunning => Process.GetProcessesByName("eldenring").Length > 0;

    private readonly string? _settingsPath;

    /// <param name="settingsPath">Fichier de réglages (null = %APPDATA%). Permet un profil séparé, ex. pour une démo.</param>
    public AppController(string? settingsPath = null)
    {
        _settingsPath = settingsPath;
        Settings = SettingsStore.Load(settingsPath);
        if (string.IsNullOrWhiteSpace(Settings.SaveFilePath))
            Settings.SaveFilePath = LiveSaveFile.FindDefaultPath() ?? "";
        Hotkeys.Pressed += a => _ = RunAsync(a);
        ApplySettings(Settings);
        _watch.Tick += async (_, _) => await WatchGameAsync();
        _watch.Start();
        _ = WatchGameAsync(); // première lecture tout de suite (personnage créé pendant que le logiciel était fermé)
    }

    public void ApplySettings(OrganizerSettings settings)
    {
        settings.Normalize();
        Settings = settings;
        SettingsStore.Save(settings, _settingsPath);
        Feedback.Enabled = settings.PlaySounds;

        Manager = null;
        ConfigurationError = null;
        PendingCharacter = null;
        _lastSeenWrite = default;
        if (string.IsNullOrWhiteSpace(settings.SaveFilePath) || !File.Exists(settings.SaveFilePath))
        {
            ConfigurationError = "Fichier de save Elden Ring introuvable. Indique-le dans les paramètres (ER0000.sl2).";
        }
        else
        {
            try
            {
                Manager = new SaveManager(new SaveLibrary(settings.LibraryPath), new LiveSaveFile(settings.SaveFilePath), settings.MaxPracticeBackups);
                var initial = Manager.EnsureInitialBackup();
                if (initial != null)
                    Notify("Copie initiale", "Ta partie actuelle a été copiée dans la bibliothèque par sécurité.", false);
            }
            catch (Exception e)
            {
                Manager = null;
                ConfigurationError = "Impossible d'ouvrir la bibliothèque : " + e.Message;
            }
        }

        HotkeyErrors = Hotkeys.Apply(settings.Hotkeys);
        Changed?.Invoke();
    }

    public Task RunAsync(HotkeyAction action) => action switch
    {
        HotkeyAction.QuickSave => SaveNowAsync(),
        HotkeyAction.ReloadLast => ReloadAsync(),
        HotkeyAction.LoadSelected => SelectedSaveId is { } id ? LoadAsync(id) : Fail("Aucune save sélectionnée dans la liste."),
        HotkeyAction.RestoreMainRun => RestoreMainRunAsync(),
        HotkeyAction.ToggleWindow => Toggle(),
        _ => Task.CompletedTask,
    };

    public Task SaveNowAsync(string? name = null) => Run(m =>
    {
        var e = m.CreateSave(name);
        return ("Save créée", $"« {e.Name} »");
    }, isLoad: false);

    public Task LoadAsync(string id) => Run(m => Describe(m.Load(id)), isLoad: true);

    public Task ReloadAsync() => Run(m => Describe(m.ReloadTarget()), isLoad: true);

    public Task RestoreMainRunAsync() => Run(m => Describe(m.RestoreMainRun()), isLoad: true);

    // ================================================================= Parties

    public Task SwitchRunAsync(string runId) => Run(m =>
    {
        var r = m.SwitchRun(runId);
        string next = IsGameRunning ? "Charge ton personnage depuis l'écran titre." : "Lance le jeu et continue.";
        return ("Partie changée", $"Tu reprends « {r.Run.Name} » là où tu l'avais laissée. {next}");
    }, isLoad: true);

    public Task StartNewRunAsync() => Run(m =>
    {
        var run = m.StartNewRun();
        return ("Nouvelle partie prête", $"« {run.Name} » : lance une nouvelle partie dans le jeu et crée ton personnage, il sera détecté automatiquement.");
    }, isLoad: false);

    /// <summary>Crée une partie pour le personnage détecté (ou le rattache à la nouvelle partie en attente).</summary>
    public Task AdoptPendingCharacterAsync()
    {
        if (PendingCharacter is not { } c) return Task.CompletedTask;
        PendingCharacter = null;
        return Run(m => DescribeAdopt(m.AdoptCharacter(c), c), isLoad: false);
    }

    public Task IgnorePendingCharacterAsync()
    {
        if (PendingCharacter is not { } c) return Task.CompletedTask;
        PendingCharacter = null;
        return Run(m =>
        {
            m.IgnoreCharacter(c);
            return ("Personnage ignoré", $"« {c.Name} » ne sera plus signalé.");
        }, isLoad: false);
    }

    public Task RenameRunAsync(string runId, string name) => Run(m =>
    {
        m.RenameRun(runId, name);
        return ("Partie renommée", $"« {name} »");
    }, isLoad: false, silent: true);

    public Task DeleteRunAsync(string runId, string name) => Run(m =>
    {
        int n = m.DeleteRun(runId);
        return ("Partie supprimée", $"« {name} » : {n} save{(n > 1 ? "s" : "")} déplacée{(n > 1 ? "s" : "")} dans la corbeille du logiciel.");
    }, isLoad: false);

    private static (string, string) DescribeAdopt((RunInfo Run, bool Created) r, CharacterInfo c) => r.Created
        ? ("Nouvelle partie créée", $"« {r.Run.Name} » (niv. {c.Level}). Ton ancienne partie est mise de côté : tu peux la reprendre depuis le sélecteur de partie.")
        : ("Personnage détecté", $"La partie « {r.Run.Name} » suit maintenant {c.Name} (niv. {c.Level}).");

    /// <summary>
    /// Surveille la save du jeu : à chaque écriture, relit les personnages. Un personnage inconnu
    /// (nouvelle partie lancée dans le jeu) est rattaché tout seul à une partie en attente,
    /// sinon il est proposé à l'utilisateur.
    /// </summary>
    private async Task WatchGameAsync()
    {
        var manager = Manager;
        if (manager == null || _polling || _busy.CurrentCount == 0) return;
        DateTime write;
        try { write = File.GetLastWriteTimeUtc(manager.Live.Path); }
        catch (IOException) { return; }
        if (write == _lastSeenWrite) return;

        _polling = true;
        try
        {
            var (chars, detected, activeRun) = await Task.Run(() =>
            {
                var c = CharacterReader.ReadFromFile(manager.Live.Path);
                return (c, c == null ? null : manager.DetectNewCharacter(c), manager.GetStatus().Run);
            });
            if (chars == null) return; // lecture pendant une écriture du jeu : on réessaiera
            _lastSeenWrite = write;
            LiveCharacters = chars;

            if (detected != null && detected != PendingCharacter)
            {
                if (activeRun.CharacterSlot == null)
                {
                    // Partie créée avec « Nouvelle partie » : on lui rattache le personnage sans rien demander.
                    PendingCharacter = detected;
                    _polling = false;
                    await AdoptPendingCharacterAsync();
                    return;
                }
                PendingCharacter = detected;
                Feedback.Saved();
                Notify("Nouveau personnage détecté", $"« {detected.Name} » (niv. {detected.Level}). Crée une partie pour lui depuis la fenêtre du logiciel.", false);
            }
            Changed?.Invoke();
        }
        finally
        {
            _polling = false;
        }
    }

    private static (string, string) Describe(LoadResult r)
    {
        string next = IsGameRunning ? "Charge ton personnage depuis l'écran titre." : "Lance le jeu et continue ta partie.";
        string archived = r.Archived == null ? "" : $"\nPartie en cours mise à l'abri : « {r.Archived.Name} ».";
        return ("Save chargée", $"« {r.Loaded.Name} ». {next}{archived}");
    }

    private Task Toggle()
    {
        ToggleWindowRequested?.Invoke();
        return Task.CompletedTask;
    }

    private Task Fail(string message)
    {
        Feedback.Error();
        Notify("Action impossible", message, true);
        return Task.CompletedTask;
    }

    private async Task Run(Func<SaveManager, (string title, string message)> op, bool isLoad, bool silent = false)
    {
        var manager = Manager;
        if (manager == null)
        {
            await Fail(ConfigurationError ?? "Logiciel non configuré.");
            return;
        }
        if (!await _busy.WaitAsync(0))
            return; // une action est déjà en cours : on ignore l'appui

        try
        {
            var (title, message) = await Task.Run(() => op(manager));
            if (!silent)
            {
                if (isLoad) Feedback.Loaded(); else Feedback.Saved();
                Notify(title, message, false);
            }
        }
        catch (SaveOperationException e)
        {
            Feedback.Error();
            Notify("Action impossible", e.Message, true);
        }
        catch (Exception e)
        {
            Feedback.Error();
            Notify("Erreur", e.Message, true);
        }
        finally
        {
            _busy.Release();
            Changed?.Invoke();
        }
    }

    private void Notify(string title, string message, bool isError) => Notified?.Invoke(title, message, isError);

    public void Dispose()
    {
        _watch.Stop();
        Hotkeys.Dispose();
    }
}
