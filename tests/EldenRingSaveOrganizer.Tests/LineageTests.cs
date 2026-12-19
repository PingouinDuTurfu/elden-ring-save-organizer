using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.Tests;

public sealed class LineageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "eso-lineage-" + Guid.NewGuid().ToString("N"));
    private readonly string _livePath;
    private readonly SaveManager _manager;

    public LineageTests()
    {
        _livePath = Path.Combine(_root, "game", "ER0000.sl2");
        Directory.CreateDirectory(Path.GetDirectoryName(_livePath)!);
        File.WriteAllBytes(_livePath, FakeSl2.Create(1));
        _manager = new SaveManager(new SaveLibrary(Path.Combine(_root, "library")), new LiveSaveFile(_livePath));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private void GameWrites(byte seed) => File.WriteAllBytes(_livePath, FakeSl2.Create(seed));

    private SaveEntry Get(string id) => _manager.Library.Get(id)!;

    [Fact]
    public void Saves_record_their_parent_and_branch()
    {
        var initial = _manager.EnsureInitialBackup()!;
        GameWrites(2);
        var margit = _manager.CreateSave("Avant Margit");
        Assert.Equal(initial.Id, margit.ParentId);
        Assert.True(margit.OnMainLine);

        GameWrites(3);
        var load = _manager.Load(margit.Id);          // branche depuis Margit
        var mainBackup = load.Archived!;
        Assert.True(mainBackup.OnMainLine);
        Assert.Equal(margit.Id, mainBackup.ParentId);

        GameWrites(4);
        var phase2 = _manager.CreateSave("Phase 2");  // save faite dans la branche
        Assert.False(phase2.OnMainLine);
        Assert.Equal(margit.Id, phase2.ParentId);

        GameWrites(5);
        var back = _manager.RestoreMainRun();
        var practice = back.Archived!;
        Assert.False(practice.OnMainLine);
        Assert.Equal(phase2.Id, practice.ParentId);
        Assert.Equal(mainBackup.Id, _manager.GetStatus().HeadId);

        GameWrites(6);
        var later = _manager.CreateSave("Plus tard");
        Assert.True(later.OnMainLine);
        Assert.Equal(mainBackup.Id, later.ParentId);
    }

    [Fact]
    public void Graph_keeps_main_line_in_lane_zero_and_branches_aside()
    {
        _manager.EnsureInitialBackup();
        GameWrites(2);
        var margit = _manager.CreateSave("Avant Margit");
        GameWrites(3);
        _manager.Load(margit.Id);
        GameWrites(4);
        var phase2 = _manager.CreateSave("Phase 2");
        GameWrites(5);
        _manager.RestoreMainRun();

        var status = _manager.GetStatus();
        var rows = SaveGraph.Build(_manager.Library.List(), status.HeadId, status.OnMainRun);

        Assert.True(rows[0].IsHead);
        Assert.Equal(0, rows[0].Lane);
        foreach (var r in rows.Where(r => r.Entry is { OnMainLine: true }))
            Assert.Equal(0, r.Lane);
        var phase2Row = rows.Single(r => r.Entry?.Id == phase2.Id);
        Assert.NotEqual(0, phase2Row.Lane);
        Assert.True(phase2Row.StartsBranch || rows.Any(r => r.Entry?.ParentId == margit.Id && r.Lane != 0));
        // La branche rejoint « Avant Margit » sur la colonne principale.
        var margitRow = rows.Single(r => r.Entry?.Id == margit.Id);
        Assert.Contains(margitRow.Upper, s => s.FromLane != 0 && s.ToLane == 0);
        Assert.All(rows, r => Assert.Equal(rows[0].LaneCount, r.LaneCount));
    }

    [Fact]
    public void Hidden_saves_are_bridged_in_graph()
    {
        _manager.EnsureInitialBackup();
        GameWrites(2);
        var a = _manager.CreateSave("A");
        GameWrites(3);
        var b = _manager.CreateSave("B");
        GameWrites(4);
        var c = _manager.CreateSave("C");

        var rows = SaveGraph.Build(_manager.Library.List(), c.Id, true, e => e.Id != b.Id);
        var cRow = rows.Single(r => r.Entry?.Id == c.Id);
        Assert.Contains(cRow.Lower, s => s.FromLane == 0);       // C est relié vers le bas…
        Assert.DoesNotContain(rows, r => r.Entry?.Id == b.Id);   // …à A, en sautant B
        Assert.Equal(a.Id, rows[^2].Entry!.Id);
    }

    [Fact]
    public void Trash_reattaches_children_to_grandparent()
    {
        var initial = _manager.EnsureInitialBackup()!;
        GameWrites(2);
        var a = _manager.CreateSave("A");
        GameWrites(3);
        var b = _manager.CreateSave("B");

        _manager.Trash(a.Id);

        Assert.Equal(initial.Id, Get(b.Id).ParentId);
        Assert.True(Directory.Exists(Path.Combine(_manager.Library.TrashPath, a.Id)));
    }

    [Fact]
    public void Legacy_library_is_migrated()
    {
        // Bibliothèque « v1 » : pas de parent, pas de version de schéma.
        var lib = _manager.Library;
        GameWrites(2);
        var snap = new LiveSaveFile(_livePath).ReadSnapshot();
        var main = lib.Add(snap, SaveKind.MainRunBackup, "Partie principale");
        Thread.Sleep(5);
        var save = lib.Add(snap, SaveKind.Manual, "Boss");
        Thread.Sleep(5);
        var practice = lib.Add(snap, SaveKind.PracticeBackup, "Partie après « Boss »");
        lib.SaveState(new LibraryState { CurrentBasedOnId = save.Id });

        var migrated = new SaveManager(lib, new LiveSaveFile(_livePath));

        Assert.Equal(main.Id, lib.Get(save.Id)!.ParentId);
        Assert.Equal(save.Id, lib.Get(practice.Id)!.ParentId);
        Assert.False(lib.Get(practice.Id)!.OnMainLine);
        Assert.Equal(save.Id, migrated.GetStatus().HeadId);
    }
}
