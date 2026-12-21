using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.Tests;

public sealed class RunTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "eso-runs-" + Guid.NewGuid().ToString("N"));
    private readonly string _livePath;
    private SaveManager _manager = null!;

    private static readonly CharacterInfo Tarnished = new(0, "Tarnished", 50, 36_000);

    public RunTests()
    {
        _livePath = Path.Combine(_root, "game", "ER0000.sl2");
        Directory.CreateDirectory(Path.GetDirectoryName(_livePath)!);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private void Game(byte seed, params CharacterInfo[] chars) => File.WriteAllBytes(_livePath, FakeSl2.Create(seed, chars));
    private byte[] Live => File.ReadAllBytes(_livePath);

    private void Start(byte seed, params CharacterInfo[] chars)
    {
        Game(seed, chars);
        _manager = new SaveManager(new SaveLibrary(Path.Combine(_root, "library")), new LiveSaveFile(_livePath));
        _manager.EnsureInitialBackup();
    }

    [Fact]
    public void Reads_characters_from_save()
    {
        var data = FakeSl2.Create(1, Tarnished, new CharacterInfo(3, "Mage", 12, 4000));
        var chars = CharacterReader.Read(data);
        Assert.Equal(2, chars.Count);
        Assert.Equal("Tarnished", chars[0].Name);
        Assert.Equal(3, chars[1].Slot);
        Assert.Equal(12, chars[1].Level);

        File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "eso-chars.sl2"), data);
        Assert.Equal(2, CharacterReader.ReadFromFile(Path.Combine(Path.GetTempPath(), "eso-chars.sl2"))!.Count);
    }

    [Fact]
    public void Reads_real_save_characters_if_present()
    {
        var path = LiveSaveFile.FindDefaultPath();
        if (path == null) return;
        Assert.NotNull(CharacterReader.ReadFromFile(path));
    }

    [Fact]
    public void First_run_is_named_after_its_character()
    {
        Start(1, Tarnished);
        var status = _manager.GetStatus();
        Assert.Equal("Tarnished", status.Run.Name);
        Assert.Equal(0, status.Run.CharacterSlot);
        Assert.Single(status.Runs);
        Assert.Null(_manager.DetectNewCharacter());
    }

    [Fact]
    public void New_run_from_menu_adopts_the_character_created_in_game()
    {
        Start(1, Tarnished);
        Game(2, Tarnished);
        var save = _manager.CreateSave("Avant Margit");
        Game(3, Tarnished with { SecondsPlayed = 40_000 });

        var run2 = _manager.StartNewRun();
        Assert.Equal("Partie 2", run2.Name);
        var first = _manager.GetStatus().Runs.Single(r => r.Name == "Tarnished");
        Assert.NotNull(first.ResumeId);
        Assert.True(Live.SequenceEqual(FakeSl2.Create(3, Tarnished with { SecondsPlayed = 40_000 }))); // jeu non touché

        // Dans le jeu : nouvelle partie, nouveau personnage dans l'emplacement 1.
        var mage = new CharacterInfo(1, "Mage", 1, 120);
        Game(4, Tarnished with { SecondsPlayed = 40_000 }, mage);
        var detected = _manager.DetectNewCharacter();
        Assert.Equal(mage, detected);

        var (run, created) = _manager.AdoptCharacter(detected!);
        Assert.False(created);
        Assert.Equal(run2.Id, run.Id);
        Assert.Equal("Mage", run.Name);
        var entries = _manager.ListRun(run.Id);
        Assert.Single(entries);
        Assert.Equal(SaveKind.Initial, entries[0].Kind);
        Assert.Null(_manager.DetectNewCharacter());

        // L'historique de la première partie n'apparaît pas dans la nouvelle.
        Assert.DoesNotContain(entries, e => e.Id == save.Id);
    }

    [Fact]
    public void Character_appearing_without_menu_creates_a_new_run()
    {
        Start(1, Tarnished);
        var mage = new CharacterInfo(1, "Mage", 1, 60);
        Game(2, Tarnished, mage);

        var (run, created) = _manager.AdoptCharacter(_manager.DetectNewCharacter()!);

        Assert.True(created);
        Assert.Equal("Mage", run.Name);
        Assert.Equal(2, _manager.GetStatus().Runs.Count);
        Assert.Equal(run.Id, _manager.GetStatus().Run.Id);
    }

    [Fact]
    public void Restarting_same_slot_and_name_is_detected()
    {
        Start(1, Tarnished);
        Game(2, Tarnished with { Level = 1, SecondsPlayed = 30 });
        Assert.NotNull(_manager.DetectNewCharacter());
        _manager.IgnoreCharacter(_manager.DetectNewCharacter()!);
        Assert.Null(_manager.DetectNewCharacter());
    }

    [Fact]
    public void Switching_runs_resumes_each_where_it_was_left_without_losing_anything()
    {
        Start(1, Tarnished);
        Game(2, Tarnished);
        var margit = _manager.CreateSave("Avant Margit");
        Game(3, Tarnished);
        _manager.Load(margit.Id);                        // run A : branche d'entraînement
        Game(4, Tarnished);                              // run A : état d'entraînement en cours

        var mage = new CharacterInfo(1, "Mage", 1, 60);
        Game(5, Tarnished, mage);                        // nouveau perso dans le jeu
        var (runB, _) = _manager.AdoptCharacter(_manager.DetectNewCharacter()!);
        Game(6, Tarnished, mage with { SecondsPlayed = 3000 });
        var runA = _manager.GetStatus().Runs.Single(r => r.Id != runB.Id);

        _manager.SwitchRun(runA.Id);                     // retour à A
        Assert.True(Live.SequenceEqual(FakeSl2.Create(5, Tarnished, mage))); // là où on avait quitté A
        var status = _manager.GetStatus();
        Assert.Equal(runA.Id, status.Run.Id);
        Assert.False(status.OnMainRun);                  // toujours dans la branche Margit
        Assert.Equal(margit.Id, status.Run.CurrentBasedOnId);

        _manager.RestoreMainRun();                       // la partie principale de A est intacte
        Assert.True(Live.SequenceEqual(FakeSl2.Create(3, Tarnished)));

        _manager.SwitchRun(runB.Id);                     // et B reprend là où on l'a laissée
        Assert.True(Live.SequenceEqual(FakeSl2.Create(6, Tarnished, mage with { SecondsPlayed = 3000 })));

        // Chaque état présent dans le jeu au moment d'une action du logiciel est conservé.
        // (L'état 4 a été remplacé par le jeu lui-même en continuant à jouer, avant toute action.)
        foreach (var (seed, chars) in new (byte, CharacterInfo[])[]
                 {
                     (1, [Tarnished]), (2, [Tarnished]), (3, [Tarnished]),
                     (5, [Tarnished, mage]), (6, [Tarnished, mage with { SecondsPlayed = 3000 }]),
                 })
        {
            var data = FakeSl2.Create(seed, chars);
            Assert.True(_manager.Library.List().Any(e =>
                File.ReadAllBytes(Path.Combine(e.DirectoryPath, SaveLibrary.SaveFileName)).SequenceEqual(data)), $"état {seed} perdu");
        }
    }

    [Fact]
    public void Saves_are_listed_per_run_and_cannot_be_loaded_across_runs()
    {
        Start(1, Tarnished);
        var a = _manager.CreateSave("A");
        _manager.StartNewRun();
        Game(2, Tarnished, new CharacterInfo(1, "Mage", 1, 60));
        _manager.AdoptCharacter(_manager.DetectNewCharacter()!);

        Assert.Throws<SaveOperationException>(() => _manager.Load(a.Id));
        Assert.DoesNotContain(_manager.ListRun(_manager.GetStatus().Run.Id), e => e.Id == a.Id);
    }

    [Fact]
    public void Deleting_a_run_moves_its_saves_to_trash()
    {
        Start(1, Tarnished);
        var firstRun = _manager.GetStatus().Run;
        _manager.CreateSave("A");
        _manager.StartNewRun();
        Assert.Throws<SaveOperationException>(() => _manager.DeleteRun(_manager.GetStatus().Run.Id));

        int moved = _manager.DeleteRun(firstRun.Id);

        Assert.True(moved >= 2);
        Assert.Single(_manager.GetStatus().Runs);
        Assert.True(Directory.EnumerateDirectories(_manager.Library.TrashPath).Count() >= 2);
    }

    [Fact]
    public void Version2_library_becomes_first_run()
    {
        Game(1, Tarnished);
        var lib = new SaveLibrary(Path.Combine(_root, "library"));
        var snap = new LiveSaveFile(_livePath).ReadSnapshot();
        var main = lib.Add(snap, SaveKind.MainRunBackup, "Partie principale", parentId: null, onMainLine: true);
        var save = lib.Add(snap, SaveKind.Manual, "Boss", parentId: main.Id, onMainLine: false);
        lib.SaveState(new LibraryState { SchemaVersion = 2, CurrentBasedOnId = save.Id, HeadId = save.Id, MainRunBackupId = main.Id });

        var manager = new SaveManager(lib, new LiveSaveFile(_livePath));
        var status = manager.GetStatus();

        Assert.Equal("Tarnished", status.Run.Name);
        Assert.Equal(save.Id, status.CurrentBasedOn?.Id);
        Assert.Equal(main.Id, status.MainRunBackup?.Id);
        Assert.All(lib.List(), e => Assert.Equal(status.Run.Id, e.RunId));
        Assert.All(lib.List(), e => Assert.Equal("Tarnished", e.Characters.Single().Name));
        Assert.Null(manager.DetectNewCharacter());
    }
}
