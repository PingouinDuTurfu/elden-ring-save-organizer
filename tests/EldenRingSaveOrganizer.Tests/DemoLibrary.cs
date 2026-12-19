using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.Tests;

/// <summary>
/// Génère une bibliothèque de démonstration (fausse save, plusieurs branches) dans le dossier
/// donné par la variable d'environnement ESO_DEMO_DIR. Sans cette variable, le test ne fait rien.
/// Lancer ensuite : EldenRingSaveOrganizer.exe --settings %ESO_DEMO_DIR%\settings.json
/// </summary>
public sealed class DemoLibrary
{
    [Fact]
    public void Generate()
    {
        string? dir = Environment.GetEnvironmentVariable("ESO_DEMO_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);

        string live = Path.Combine(dir, "game", "ER0000.sl2");
        Directory.CreateDirectory(Path.GetDirectoryName(live)!);
        byte seed = 1;
        void Play() => File.WriteAllBytes(live, FakeSl2.Create(seed++));

        Play();
        var m = new SaveManager(new SaveLibrary(Path.Combine(dir, "library")), new LiveSaveFile(live));
        m.EnsureInitialBackup();

        Play(); var margit = m.CreateSave("Avant Margit");
        Play(); m.Load(margit.Id);                         // branche Margit
        Play(); m.ReloadTarget();
        Play(); var p2 = m.CreateSave("Margit phase 2");
        p2.Notes = "Garder les flasques"; m.Library.Update(p2);
        Play(); m.ReloadTarget();
        Play(); m.RestoreMainRun();                        // retour partie principale

        Play(); var godrick = m.CreateSave("Avant Godrick");
        Play(); var rennala = m.CreateSave("Avant Rennala");
        Play(); m.Load(godrick.Id);                        // branche Godrick
        Play(); m.CreateSave("Godrick sans invocation");
        Play(); m.RestoreMainRun();
        Play(); m.Load(rennala.Id);                        // branche Rennala, en cours

        // Raccourcis par défaut : s'ils sont déjà pris par la vraie instance, la démo l'affiche simplement.
        SettingsStore.Save(new OrganizerSettings
        {
            SaveFilePath = live,
            LibraryPath = Path.Combine(dir, "library"),
            ShowNotifications = false,
            PlaySounds = false,
        }, Path.Combine(dir, "settings.json"));
    }
}
