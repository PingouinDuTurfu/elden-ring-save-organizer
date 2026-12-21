using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.Tests;

/// <summary>
/// Génère une bibliothèque de démonstration (fausse save, deux parties avec des branches, et un
/// troisième personnage tout juste créé dans le jeu) dans le dossier donné par la variable
/// d'environnement ESO_DEMO_DIR. Sans cette variable, le test ne fait rien.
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
        int tLevel = 12, tTime = 3 * 3600, mLevel = 1, mTime = 300;
        bool mage = false, prophet = false;
        void Play()
        {
            tLevel += 3; tTime += 1500;
            if (mage) { mLevel += 4; mTime += 1800; }
            var chars = new List<CharacterInfo> { new(0, "Tarnished", tLevel, tTime) };
            if (mage) chars.Add(new CharacterInfo(1, "Mage", mLevel, mTime));
            if (prophet) chars.Add(new CharacterInfo(2, "Prophète", 1, 240));
            File.WriteAllBytes(live, FakeSl2.Create(seed++, chars.ToArray()));
        }

        Play();
        var m = new SaveManager(new SaveLibrary(Path.Combine(dir, "library")), new LiveSaveFile(live));
        m.EnsureInitialBackup();

        Play(); var margit = m.CreateSave("Avant Margit");
        Play(); m.Load(margit.Id);
        Play(); m.ReloadTarget();
        Play(); var p2 = m.CreateSave("Margit phase 2");
        p2.Notes = "Garder les flasques"; m.Library.Update(p2);
        Play(); m.RestoreMainRun();
        Play(); var godrick = m.CreateSave("Avant Godrick");
        Play(); var rennala = m.CreateSave("Avant Rennala");
        Play(); m.Load(godrick.Id);
        Play(); m.CreateSave("Godrick sans invocation");
        Play(); m.RestoreMainRun();
        Play(); m.Load(rennala.Id);

        // Deuxième partie : un mage créé dans le jeu.
        mage = true;
        Play(); var (mageRun, _) = m.AdoptCharacter(m.DetectNewCharacter()!);
        Play(); var mSave = m.CreateSave("Grotte des Chevaliers");
        Play(); m.Load(mSave.Id);
        Play(); m.RestoreMainRun();
        Play(); m.CreateSave("Avant Radahn");

        // Retour à la première partie, puis un troisième personnage apparaît dans le jeu.
        var first = m.GetStatus().Runs.First(r => r.Id != mageRun.Id);
        m.SwitchRun(first.Id);
        prophet = true;
        Play();

        SettingsStore.Save(new OrganizerSettings
        {
            SaveFilePath = live,
            LibraryPath = Path.Combine(dir, "library"),
            ShowNotifications = false,
            PlaySounds = false,
        }, Path.Combine(dir, "settings.json"));
    }
}
