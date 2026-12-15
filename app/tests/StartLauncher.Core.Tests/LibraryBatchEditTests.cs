using StartLauncher.Core.Library;
using StartLauncher.Core.Model;
using StartLauncher.Core.Serialization;

namespace StartLauncher.Core.Tests;

/// <summary>LibraryEdit.Batch: bulk Delete/Enable/Disable saved as one edit.</summary>
public sealed class LibraryBatchEditTests : IDisposable
{
    private readonly StoreFixture _f = new();
    public void Dispose() => _f.Dispose();

    private int BackupCount() => Directory.Exists(_f.Paths.BackupsDir) ? Directory.GetFiles(_f.Paths.BackupsDir).Length : 0;

    [Fact]
    public void Batch_delete_removes_all_with_one_backup()
    {
        Shortcut a = Make.Url("A"), b = Make.Url("B"), c = Make.Url("C");
        _f.Seed(a, b, c);
        var store = _f.NewStore();
        store.Load();

        var r = store.Save(new LibraryEdit.Batch([new LibraryEdit.Delete(a.Id), new LibraryEdit.Delete(c.Id)]));

        Assert.Equal(SaveStatus.Saved, r.Status);
        Assert.Equal(new[] { "B" }, _f.ReadDisk().Shortcuts.Select(s => s.Name));
        Assert.Equal(1, BackupCount());
    }

    [Fact]
    public void Batch_disable_updates_all()
    {
        Shortcut a = Make.Url("A"), b = Make.Url("B");
        _f.Seed(a, b);
        var store = _f.NewStore();
        store.Load();

        var r = store.Save(new LibraryEdit.Batch([LibraryEdit.SetEnabled(a, false), LibraryEdit.SetEnabled(b, false)]));

        Assert.Equal(SaveStatus.Saved, r.Status);
        Assert.All(_f.ReadDisk().Shortcuts, s => Assert.False(s.Enabled));
    }

    [Fact]
    public void Batch_is_all_or_nothing()
    {
        Shortcut a = Make.Url("A"), b = Make.Url("B"), c = Make.Url("C");
        _f.Seed(a, b, c);
        var store = _f.NewStore();
        store.Load();
        var before = File.ReadAllBytes(_f.Paths.DefaultLibraryPath);
        var invalid = a.Clone();
        invalid.Name = "C"; // conflicts with C, which stays

        var r = store.Save(new LibraryEdit.Batch([new LibraryEdit.Delete(b.Id), new LibraryEdit.Update(invalid)]));

        Assert.Equal(SaveStatus.ValidationFailed, r.Status);
        Assert.Equal(before, File.ReadAllBytes(_f.Paths.DefaultLibraryPath));
    }

    [Fact]
    public void Batch_merges_by_id_with_external_change()
    {
        Shortcut a = Make.Url("A"), b = Make.Url("B"), x = Make.Url("X");
        _f.Seed(a, b, x);
        var store = _f.NewStore();
        store.Load();
        // Another device renames X meanwhile.
        var lib = _f.ReadDisk();
        lib.Shortcuts.Single(s => s.Id == x.Id).Name = "X2";
        File.WriteAllBytes(_f.Paths.DefaultLibraryPath, LibrarySerializer.Serialize(lib));

        var r = store.Save(new LibraryEdit.Batch([new LibraryEdit.Delete(a.Id), new LibraryEdit.Delete(b.Id)]));

        Assert.Equal(SaveStatus.Saved, r.Status);
        Assert.True(r.Merged);
        Assert.Equal(new[] { "X2" }, _f.ReadDisk().Shortcuts.Select(s => s.Name));
    }

    [Fact]
    public void Nested_batch_is_rejected()
    {
        _f.Seed(Make.Url("A"));
        var store = _f.NewStore();
        store.Load();
        Assert.Throws<ArgumentException>(() =>
            store.Save(new LibraryEdit.Batch([new LibraryEdit.Batch([])])));
    }
}
