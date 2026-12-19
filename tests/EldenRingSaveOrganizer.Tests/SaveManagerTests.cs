using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.Tests;

public sealed class SaveManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "eso-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _livePath;
    private readonly SaveManager _manager;

    public SaveManagerTests()
    {
        _livePath = Path.Combine(_root, "game", "ER0000.sl2");
        Directory.CreateDirectory(Path.GetDirectoryName(_livePath)!);
        _manager = new SaveManager(new SaveLibrary(Path.Combine(_root, "library")), new LiveSaveFile(_livePath));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    /// <summary>Simule le jeu qui sauvegarde : nouvelle progression.</summary>
    private void GameWrites(byte seed) => File.WriteAllBytes(_livePath, FakeSl2.Create(seed));

    private byte[] Live => File.ReadAllBytes(_livePath);

    private bool LibraryContains(byte[] data) =>
        _manager.Library.List().Any(e => File.ReadAllBytes(Path.Combine(e.DirectoryPath, SaveLibrary.SaveFileName)).SequenceEqual(data));

    [Fact]
    public void Validator_accepts_valid_and_rejects_corrupted()
    {
        var data = FakeSl2.Create(1);
        Assert.True(Sl2Validator.Validate(data).IsValid);

        data[^1] ^= 0xFF;
        Assert.False(Sl2Validator.Validate(data).IsValid);
        Assert.False(Sl2Validator.Validate(FakeSl2.Create(1)[..^10]).IsValid);
        Assert.False(Sl2Validator.Validate(new byte[100]).IsValid);
    }

    [Fact]
    public void Validator_accepts_real_save_if_present()
    {
        var path = LiveSaveFile.FindDefaultPath();
        if (path == null) return;
        Assert.True(new LiveSaveFile(path).ReadSnapshot().IsValid);
    }

    [Fact]
    public void Full_scenario_never_loses_any_game_state()
    {
        GameWrites(1);                       // nouvelle partie
        Assert.NotNull(_manager.EnsureInitialBackup());

        GameWrites(2);                       // le jeu progresse
        var bossSave = _manager.CreateSave("Avant Margit");
        Assert.True(Live.SequenceEqual(FakeSl2.Create(2)));  // partie en cours intacte

        GameWrites(3);                       // on continue la partie principale
        var mainRun = FakeSl2.Create(3);

        _manager.Load(bossSave.Id);          // on charge la save
        Assert.True(Live.SequenceEqual(FakeSl2.Create(2)));
        Assert.True(LibraryContains(mainRun)); // partie principale à l'abri
        Assert.False(_manager.GetStatus().OnMainRun);

        GameWrites(4);                       // essai raté contre le boss
        _manager.ReloadTarget();             // on recharge
        Assert.True(Live.SequenceEqual(FakeSl2.Create(2)));
        Assert.True(LibraryContains(FakeSl2.Create(4)));

        GameWrites(5);
        _manager.RestoreMainRun();           // retour à la partie principale
        Assert.True(Live.SequenceEqual(mainRun));
        Assert.True(_manager.GetStatus().OnMainRun);
        Assert.True(LibraryContains(FakeSl2.Create(5)));

        GameWrites(6);                       // la partie principale continue
        _manager.Load(bossSave.Id);          // nouveau chargement depuis la partie principale
        Assert.True(LibraryContains(FakeSl2.Create(6)));
        _manager.RestoreMainRun();
        Assert.True(Live.SequenceEqual(FakeSl2.Create(6))); // on reprend là où on s'était arrêté

        // Tous les états de jeu ont été conservés.
        for (byte s = 1; s <= 6; s++)
            Assert.True(LibraryContains(FakeSl2.Create(s)), $"état {s} perdu");
    }

    [Fact]
    public void Load_also_replaces_bak_and_archives_original_bak()
    {
        GameWrites(1);
        var save = _manager.CreateSave();
        GameWrites(2);
        File.WriteAllBytes(_livePath + ".bak", FakeSl2.Create(9));

        _manager.Load(save.Id);

        Assert.True(File.ReadAllBytes(_livePath + ".bak").SequenceEqual(FakeSl2.Create(1)));
        var archived = _manager.Library.Get(_manager.Library.LoadState().MainRunBackupId)!;
        Assert.True(File.ReadAllBytes(Path.Combine(archived.DirectoryPath, SaveLibrary.BakFileName)).SequenceEqual(FakeSl2.Create(9)));
    }

    [Fact]
    public void Corrupted_library_save_is_refused_and_live_untouched()
    {
        GameWrites(1);
        var save = _manager.CreateSave();
        var file = Path.Combine(save.DirectoryPath, SaveLibrary.SaveFileName);
        var bytes = File.ReadAllBytes(file);
        bytes[^1] ^= 1;
        File.WriteAllBytes(file, bytes);
        GameWrites(2);

        Assert.Throws<SaveOperationException>(() => _manager.Load(save.Id));
        Assert.True(Live.SequenceEqual(FakeSl2.Create(2)));
    }

    [Fact]
    public void Quick_save_refuses_a_torn_file()
    {
        var torn = FakeSl2.Create(1);
        torn[^5] ^= 0xFF;
        File.WriteAllBytes(_livePath, torn);
        var manager = new SaveManager(_manager.Library, new LiveSaveFile(_livePath));
        Assert.Throws<SaveOperationException>(() => manager.CreateSave());
    }

    [Fact]
    public void Torn_live_file_is_still_archived_before_load()
    {
        GameWrites(1);
        var save = _manager.CreateSave();
        var torn = FakeSl2.Create(2);
        torn[^5] ^= 0xFF;
        File.WriteAllBytes(_livePath, torn);

        var result = _manager.Load(save.Id);

        Assert.NotNull(result.Archived);
        Assert.False(result.Archived!.IsValid);
        Assert.True(LibraryContains(torn));
    }

    [Fact]
    public void Identical_live_state_is_not_duplicated()
    {
        GameWrites(1);
        var save = _manager.CreateSave();
        _manager.Load(save.Id);
        _manager.ReloadTarget();
        _manager.ReloadTarget();
        Assert.Single(_manager.Library.List());
    }

    [Fact]
    public void Practice_backup_limit_keeps_manual_and_main_run()
    {
        GameWrites(1);
        var save = _manager.CreateSave();
        _manager.MaxPracticeBackups = 2;
        _manager.Load(save.Id);
        for (byte s = 10; s < 16; s++)
        {
            GameWrites(s);
            _manager.ReloadTarget();
        }
        var list = _manager.Library.List();
        Assert.Equal(2, list.Count(e => e.Kind == SaveKind.PracticeBackup));
        Assert.Contains(list, e => e.Id == save.Id);
    }

    [Fact]
    public void Settings_roundtrip_and_conflicts()
    {
        var path = Path.Combine(_root, "settings.json");
        var s = new OrganizerSettings { SaveFilePath = "x" };
        s.Hotkeys[0].VirtualKey = 0x41;
        s.Hotkeys[1].VirtualKey = 0x41;
        s.Hotkeys[0].Modifiers = s.Hotkeys[1].Modifiers = HotkeyModifiers.Alt;
        SettingsStore.Save(s, path);
        var loaded = SettingsStore.Load(path);
        Assert.Equal("x", loaded.SaveFilePath);
        Assert.Equal(Enum.GetValues<HotkeyAction>().Length, loaded.Hotkeys.Count);
        Assert.Single(loaded.FindConflicts());
    }
}
