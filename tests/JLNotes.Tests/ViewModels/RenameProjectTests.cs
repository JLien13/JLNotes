using System.IO;
using JLNotes.Models;
using JLNotes.Services;
using JLNotes.ViewModels;

namespace JLNotes.Tests.ViewModels;

// Settings > Projects > Rename: MainViewModel.RenameProject gives a project a new name
// everywhere it is kept (every note in it, the shared list, this PC's repo folder for it),
// or moves its notes into another project, or out of any.
public class RenameProjectTests : IDisposable
{
    private readonly string _dir;
    private readonly NoteService _notes;
    private readonly SettingsService _settings;
    private readonly ProjectService _projects;

    public RenameProjectTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"jlnotes-rename-{Guid.NewGuid()}");
        Directory.CreateDirectory(Path.Combine(_dir, "notes"));
        _notes = new NoteService(Path.Combine(_dir, "notes"));
        _settings = new SettingsService(_dir);
        _projects = new ProjectService(_dir);
    }

    public void Dispose()
    {
        _notes.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private Note Saved(string title, string project)
    {
        var note = new Note { Title = title, Body = "b", Project = project, Created = new DateTime(2026, 12, 1) };
        _notes.Save(note);
        return note;
    }

    private string ProjectOnDisk(Note note) =>
        Note.ParseFromMarkdown(File.ReadAllText(note.FilePath), note.FilePath).Project;

    private MainViewModel Main() => new(_notes, _projects, _settings) { ViewMode = "split" };

    [Fact]
    public void Rename_MovesEveryNote_AndEverySpelling_ToTheNewName()
    {
        var a = Saved("A", "vg-fleet");
        var b = Saved("B", "VG-Fleet");
        var other = Saved("C", "A1i");
        var main = Main();

        Assert.Equal(0, main.RenameProject("VG-Fleet", "Fleet"));

        Assert.Equal(["Fleet", "Fleet", "A1i"], new[] { a, b, other }.Select(ProjectOnDisk));
        Assert.Equal(["A1i", "Fleet"], main.ProjectCatalog.Rows.Select(r => r.Name));
    }

    [Fact]
    public void Rename_DoesNotTouchANotesUpdatedDate()
    {
        Saved("A", "Tooling");
        var updated = _notes.LoadAll().Single().Updated;

        Main().RenameProject("Tooling", "Tools");

        Assert.Equal(updated, _notes.LoadAll().Single().Updated);
    }

    [Fact]
    public void Rename_OntoAnotherProject_MergesThem_AndThatOneKeepsItsColor()
    {
        _projects.Save([new ProjectInfo { Name = "Tools", Color = "#222222" }]);
        var stray = Saved("A", "Tooling");
        Saved("B", "Tools");
        var main = Main();

        main.RenameProject("Tooling", "Tools");

        Assert.Equal("Tools", ProjectOnDisk(stray));
        var row = Assert.Single(main.ProjectCatalog.Rows);
        Assert.Equal(("Tools", 2), (row.Name, row.Notes));
        Assert.Equal("#222222", Assert.Single(_projects.Load()).Color);
    }

    [Fact]
    public void Rename_ToNoProject_TakesTheNotesOutOfAnyProject()
    {
        _projects.Save([new ProjectInfo { Name = "Tooling" }]);
        var note = Saved("A", "Tooling");
        var main = Main();

        main.RenameProject("Tooling", "");

        Assert.Equal("", ProjectOnDisk(note));
        Assert.Empty(main.ProjectCatalog.Rows);
        Assert.Empty(_projects.Load());
    }

    [Fact]
    public void Rename_CarriesThisPcsRepoFolder_UnlessTheOtherProjectHasOne()
    {
        Saved("A", "Old");
        Saved("B", "Mine");
        Saved("C", "Theirs");
        _settings.SetProjectRepo("Old", @"C:\old");
        _settings.SetProjectRepo("Mine", @"C:\mine");
        _settings.SetProjectRepo("Theirs", @"C:\theirs");
        var main = Main();

        main.RenameProject("Old", "New");
        main.RenameProject("Mine", "Theirs");

        Assert.Equal(new Dictionary<string, string> { ["New"] = @"C:\old", ["Theirs"] = @"C:\theirs" },
            _settings.Load().ProjectRepos);
    }

    [Fact]
    public void Rename_OfTheProjectTheHeaderShows_MovesTheHeaderToTheNewName()
    {
        Saved("A", "Tooling");
        var main = Main();
        main.SelectedProject = "Tooling";

        main.RenameProject("tooling", "Tools");

        Assert.Equal("Tools", main.SelectedProject);
        Assert.DoesNotContain("Tooling", main.Projects); // the old name is gone from the dropdown
        Assert.Single(main.SplitNotes);
    }

    [Fact]
    public void Rename_ToAnotherSpelling_OfTheProjectTheHeaderShows_SettlesOnTheNewSpelling()
    {
        Saved("A", "vg-fleet");
        Saved("B", "VG-Fleet");
        var main = Main();
        main.SelectedProject = "vg-fleet";

        main.RenameProject("vg-fleet", "VG-Fleet");

        Assert.Equal("VG-Fleet", main.SelectedProject);
        Assert.Equal([ProjectCatalog.AllProjects, "VG-Fleet"], main.Projects);
    }

    [Fact]
    public void Rename_WhileTheNoteIsOpenInTheSplitPane_TheEditorDoesNotSaveTheOldProjectBack()
    {
        var note = Saved("A", "Tooling");
        var main = Main();
        var item = main.SplitNotes.Single();
        main.SelectedSplitNote = item;
        item.EditTitle = "A, typed before the rename";

        main.RenameProject("Tooling", "Tools");
        main.SaveSplitEditor();
        item.EditTitle = "A, typed after";
        main.SaveSplitEditor();

        var onDisk = _notes.LoadAll().Single();
        Assert.Equal(("A, typed after", "Tools"), (onDisk.Title, onDisk.Project));
        Assert.Equal("Tools", item.SplitProjectChoice);
        Assert.False(_notes.HasClash(onDisk.FilePath)); // its own rename is not someone else's change
    }

    [Fact]
    public void Rename_OfANoteTheSyncToolHolds_LeavesIt_AndASecondRunFinishes()
    {
        var held = Saved("A", "Tooling");
        var free = Saved("B", "Tooling");
        var main = Main();

        int notMoved;
        // The sync tool has it open: it can be read, not written.
        using (File.Open(held.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            notMoved = main.RenameProject("Tooling", "Tools");

        Assert.Equal(1, notMoved);
        Assert.Equal(("Tooling", "Tools"), (ProjectOnDisk(held), ProjectOnDisk(free)));
        Assert.Equal(["Tooling", "Tools"], main.ProjectCatalog.Rows.Select(r => r.Name));

        Assert.Equal(0, main.RenameProject("Tooling", "Tools"));
        Assert.Equal("Tools", ProjectOnDisk(held));
    }

    [Fact]
    public void Rename_WhenTheSharedListCannotBeWritten_ChangesNothing()
    {
        _projects.Save([new ProjectInfo { Name = "Tooling" }]);
        var note = Saved("A", "Tooling");
        _settings.SetProjectRepo("Tooling", @"C:\tooling");
        var main = Main();
        File.WriteAllText(Path.Combine(_dir, "projects.json"), "[{\"name\":\"Tool"); // another PC is writing it

        Assert.ThrowsAny<IOException>(() => main.RenameProject("Tooling", "Tools"));

        Assert.Equal("Tooling", ProjectOnDisk(note));
        Assert.Equal(@"C:\tooling", _settings.Load().ProjectRepos["Tooling"]);
    }
}
