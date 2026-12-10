# Settings: rename and merge projects

Recommendation from a look at the Settings window only (task JLMINIPC-110, 2026-12-09).

## The problem, as JL meets it

The project list has grown out of hand and Settings cannot tidy it.

- The notes folder holds about 26 projects. Only 3 are on the shared list (VasoGuard, A1i,
  CorVascular); the rest exist only because a note names them. 16 of them hold a single note.
- Near-duplicates sit side by side: Tools / Tooling / Personal Tools, Personal / Home,
  CorVascular / CorVascular Website, PC / Hardware, and VG-Fleet written two ways
  (7 notes "VG-Fleet", 4 "vg-fleet").
- Every one of them shows in the header filter, the split pane's project picker, the
  grouped view and the Settings list.
- Settings offers Add, Remove and Browse Repo. Remove refuses any project that still has a
  note ("Move them to another project first"), and there is no way to move them except
  opening each note and changing its project by hand. There is no rename at all.
- The Settings rows do not show how many notes a project has, or its color, so you cannot
  see which ones are strays, or why Remove will refuse, until you click.

## The change

One new action in Settings > Projects: **Rename…** (it also merges).

- Pick a project, click Rename…. A small dialog shows an editable list: type a new name to
  rename it, or pick an existing project to merge into it. "No project" is in the list too.
- It says plainly what will happen before it does it:
  "Move the 1 note in Tooling into Tools? Tooling goes away." or
  "Rename CorVascular Website to Web (3 notes)?"
- Remove on a project that still has notes opens the same dialog ("Move its 4 notes to…,
  then remove it"), instead of the dead-end message. One operation, two doors.
- Each row in the list shows the project's color dot and its note count ("1 note",
  "222 notes"), so strays stand out and Remove's outcome is visible before the click.
- Renaming onto the same name with different capitals settles mixed spellings: renaming
  VG-Fleet to VG-Fleet rewrites the 4 "vg-fleet" notes to one spelling.

With this, cleaning the 26 down to the handful JL actually uses is a few minutes of clicks,
and the header filter becomes usable again.

## How it is built (one source of truth for each fact)

A project's name lives in three stores today. The rename touches each through the one
writer it already has, and one method decides the order.

| Fact | Where it lives | Its one writer (today or new) |
|---|---|---|
| A note's project | `project:` in each note file | `NoteService.Save` (existing) |
| Shared list entry and its color | `projects.json` | new `ProjectService.Rename(from, to)` |
| This PC's repo folder for it | `settings.json` `projectRepos` | new `SettingsService.RenameProjectRepo(from, to)`, next to `SetProjectRepo` |
| Which names are "the same" | `ProjectCatalog.Same` | unchanged: every match goes through it |
| A project's color on screen | `ProjectCatalog.BrushOf` | unchanged: the Settings dot reads it too |
| "1 note" / "N notes" wording | inline in `RemoveProject_Click` today | moves to `ProjectRow.NotesText`, used by the row and the message |

**`MainViewModel.RenameProject(from, to)`** is the one place that runs a rename, in this
order:

1. Flush every open editor (`SaveOpenEditors`), so no editor saves the old project back.
2. `ProjectService.Rename` first, because it is the step that can refuse (the shared list is
   being written by another PC: it throws, and nothing has changed yet). In place when `to`
   is new (the entry keeps its color); when `to` already exists, `from`'s entry is dropped and
   `to` keeps its own color. A `from` that was never registered (most of JL's) is a no-op.
3. `SettingsService.RenameProjectRepo`: `from`'s repo folder on this PC carries over unless
   `to` already has one.
4. Every note whose project is `Same(from)` gets `to` and is saved with
   `stampUpdated: false`, so date-sorted views do not reshuffle. NoteService's existing clash
   handling covers a note another PC changes at the same moment.
5. If the header filter is on `from`, it moves to `to` first (ProjectCatalog keeps the
   selected filter listed, so the old name would otherwise linger in the dropdown).
6. `RefreshNotes()`: ProjectCatalog rebuilds the filter, picker, groups and Settings rows.

Running it again finishes a rename that stopped partway (a note file locked by Dropbox), the
same way picking a notes folder again finishes its copy. The message says so.

**SettingsWindow** takes the `MainViewModel` instead of three of its parts (it already gets
SettingsService, ProjectService and ProjectCatalog from it) and calls `RenameProject`. The
row template adds the color dot and `NotesText`. The new dialog follows AddProjectWindow's
look and keys (Enter / Esc).

## What it touches

- `src/JLNotes/Views/SettingsWindow.xaml` and `.xaml.cs`: Rename… button, row template,
  Remove-with-notes path, constructor.
- `src/JLNotes/Views/RenameProjectWindow.xaml` and `.xaml.cs`: new, small.
- `src/JLNotes/Views/MainPanelWindow.xaml.cs`: passes the view model to Settings.
- `src/JLNotes/ViewModels/MainViewModel.cs`: `RenameProject`.
- `src/JLNotes/Services/ProjectService.cs`: `Rename`.
- `src/JLNotes/Services/SettingsService.cs`: `RenameProjectRepo`; the comment on
  `AppSettings.ProjectRepos` changes to "SettingsService is the one writer".
- `src/JLNotes/Services/ProjectCatalog.cs`: `ProjectRow` gains `Color` and `NotesText`.
- Tests: `ProjectServiceTests` (in place keeps color, merge keeps the target's color,
  unregistered is a no-op, a list not whole throws and changes nothing), a new
  `ViewModels/RenameProjectTests` (notes moved, mixed spellings settled, filter follows,
  open editor not saved back, a second run finishes a partial one).

## Known limit

Each PC keeps its own repo folder per project name. After a rename, the other PCs show
"No repo folder on this PC" for that project until they pick it again in Settings. JL's
projects with repo folders are the three big ones, which are the least likely to be renamed,
so this is accepted for a first version. If it matters later, `projects.json` can keep a
project's former names and `ProjectCatalog.RepoOf` (its one reader) can look under them.

## Also seen in Settings (smaller, not part of this change)

- Changing "Close button" does not update the main window's close button tooltip until
  something else refreshes it: that handler does not raise `SettingsChanged`, unlike the
  subtitle one.
- The choices for Theme, Show under title and Close button are spelled in four places each
  (AppSettings defaults, the XAML items, the index mapping in both directions in
  SettingsWindow, and the readers). The XAML `Tag` values are never read. One table per
  setting would remove the index coupling.
- The window has no scroll: at its minimum height (480) the Projects list gets no room and
  the buttons under it are cut off.
