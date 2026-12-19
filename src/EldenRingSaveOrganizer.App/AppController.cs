using System.Diagnostics;
using System.IO;
using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.App;

/// <summary>Relie les réglages, le moteur de saves, les raccourcis et l'interface.</summary>
public sealed class AppController : IDisposable
{
    private readonly SemaphoreSlim _busy = new(1, 1);

    public OrganizerSettings Settings { get; private set; }
    public SaveManager? Manager { get; private set; }
    public string? ConfigurationError { get; private set; }
    public HotkeyService Hotkeys { get; } = new();
    public List<string> HotkeyErrors { get; private set; } = [];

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
    }

    public void ApplySettings(OrganizerSettings settings)
    {
        settings.Normalize();
        Settings = settings;
        SettingsStore.Save(settings, _settingsPath);
        Feedback.Enabled = settings.PlaySounds;

        Manager = null;
        ConfigurationError = null;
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

    private async Task Run(Func<SaveManager, (string title, string message)> op, bool isLoad)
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
            if (isLoad) Feedback.Loaded(); else Feedback.Saved();
            Notify(title, message, false);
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

    public void Dispose() => Hotkeys.Dispose();
}
