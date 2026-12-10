using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using JLNotes.Services;
using JLNotes.ViewModels;

namespace JLNotes.Views;

public partial class SettingsWindow : Window
{
    private readonly MainViewModel _main;
    private readonly SettingsService _settingsService;
    private readonly ProjectService _projectService;
    private readonly ProjectCatalog _projects;
    private readonly ClaudeSkill _claudeSkill;
    private bool _initialized;

    /// <summary>The main view reads everything again, its project list included.</summary>
    public event Action? SettingsChanged;

    /// <param name="main">The main view: its settings, its projects (the list this window
    /// shows) and its notes, which a project rename moves.</param>
    public SettingsWindow(MainViewModel main, ClaudeSkill claudeSkill)
    {
        _main = main;
        _settingsService = main.SettingsService;
        _projectService = main.ProjectService;
        _projects = main.ProjectCatalog;
        _claudeSkill = claudeSkill;
        InitializeComponent();

        var settings = _settingsService.Load();

        ThemeCombo.SelectedIndex = settings.Theme == "light" ? 1 : 0;
        SubtitleCombo.SelectedIndex = settings.SubtitleDisplay switch
        {
            "repo" => 1,
            "tags" => 2,
            _ => 0 // project
        };
        CloseBehaviorCombo.SelectedIndex = settings.CloseBehavior == "quit" ? 1 : 0;
        ConfirmDeleteCheck.IsChecked = settings.ConfirmDelete;
        AutoStartCheck.IsChecked = _settingsService.GetAutoStart();

        ProjectList.ItemsSource = _projects.Rows;

        VersionText.Text = $"Version {UpdateService.CurrentVersion}";
        NotesFolderText.Text = AppPaths.DataDir;
        ShowClaude(() => _claudeSkill.State);

        _initialized = true;
    }

    /// <summary>Settings face of ClaudeSkill: what it says about this PC and the one
    /// button it offers, after <paramref name="act"/> (a look, or Connect).</summary>
    private void ShowClaude(Func<ClaudeSkillState> act)
    {
        string? button = null;
        try
        {
            (ClaudeStatusText.Text, button) = _claudeSkill.Describe(act());
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            ClaudeStatusText.Text = $"Claude's folder could not be read or written: {ex.Message}";
        }
        ClaudeConnectButton.Content = button;
        ClaudeConnectButton.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ConnectClaude_Click(object sender, RoutedEventArgs e) => ShowClaude(_claudeSkill.Connect);

    private void CopyClaudeInstructions_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_claudeSkill.Instructions);
            ClaudeStatusText.Text = "Copied. Paste it to your AI, and it sets itself up to use your notes.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            ClaudeStatusText.Text = "Another program is using the clipboard. Try again.";
        }
    }

    // Settings face of the self-updater. First click checks; if a newer release
    // exists the button becomes "Install X" and the next click downloads + runs it.
    private Version? _pendingUpdate;

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is not App app) return;
        UpdateButton.IsEnabled = false;
        try
        {
            if (_pendingUpdate == null)
            {
                UpdateStatusText.Text = "Checking…";
                var res = await app.CheckForUpdateAsync(); // shared with the header link
                if (!res.Ok)
                    UpdateStatusText.Text = "Could not check for updates: " + res.Error;
                else if (res.UpToDate)
                    UpdateStatusText.Text = "You're on the latest version.";
                else
                {
                    _pendingUpdate = res.Latest;
                    UpdateStatusText.Text = $"Version {res.Latest} is available. Installing closes and reopens the app; your notes are untouched.";
                    UpdateButton.Content = $"Install {res.Latest}";
                }
                return;
            }

            var result = await app.RunUpdateAsync(text => UpdateStatusText.Text = text);
            if (!result.Launched)
            {
                _pendingUpdate = null;
                UpdateButton.Content = "Check for updates";
            }
        }
        finally
        {
            UpdateButton.IsEnabled = true;
        }
    }

    /// <summary>Settings face of NotesFolder.Change: pick a folder, say plainly what will
    /// happen to the notes, then App adds them there, switches and restarts.</summary>
    private void ChangeNotesFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is not App app) return;
        var current = AppPaths.DataDir;
        var dialog = new OpenFolderDialog
        {
            Title = "Pick the folder for your notes (a Dropbox folder shares them between PCs)",
            InitialDirectory = current
        };
        if (dialog.ShowDialog(this) != true) return;

        var target = dialog.FolderName;
        if (NotesFolder.ProblemWith(AppPaths.LocalDir, current, target) is { } problem)
        {
            MessageBox.Show(this, problem, "Notes folder", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, NotesFolder.WhatChangeWillDo(current, target), "Notes folder",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            app.ChangeNotesFolder(target, this);
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;

        var settings = _settingsService.Load();
        settings.Theme = ThemeCombo.SelectedIndex == 1 ? "light" : "dark";
        _settingsService.Save(settings);

        if (Application.Current is App app)
            app.ApplyTheme(settings.Theme);
    }

    private void SubtitleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;

        var settings = _settingsService.Load();
        settings.SubtitleDisplay = SubtitleCombo.SelectedIndex switch
        {
            1 => "repo",
            2 => "tags",
            _ => "project"
        };
        _settingsService.Save(settings);
        SettingsChanged?.Invoke();
    }

    private void CloseBehaviorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;

        var settings = _settingsService.Load();
        settings.CloseBehavior = CloseBehaviorCombo.SelectedIndex == 1 ? "quit" : "tray";
        _settingsService.Save(settings);
    }

    private void ConfirmDelete_Changed(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;

        var settings = _settingsService.Load();
        settings.ConfirmDelete = ConfirmDeleteCheck.IsChecked == true;
        _settingsService.Save(settings);
    }

    private void AutoStart_Changed(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;

        // Registry is the source of truth for auto-start; nothing to save in json.
        _settingsService.SetAutoStart(AutoStartCheck.IsChecked == true);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void AddProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddProjectWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            ChangeProjects(() =>
            {
                _projectService.Add(dialog.ProjectName);
                if (dialog.RepoPath.Length > 0)
                    _settingsService.SetProjectRepo(dialog.ProjectName, dialog.RepoPath);
            });
        }
    }

    private void RemoveProject_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is not ProjectRow selected) return;

        // A project stays for as long as a note is in it, so its notes move first.
        if (selected.Notes > 0)
        {
            MoveProject(selected, "Remove project",
                $"\"{selected.Name}\" still has {selected.NotesText}. Pick a project for " +
                $"{(selected.Notes == 1 ? "it" : "them")}, and \"{selected.Name}\" goes away.",
                "Move and remove", startWith: "");
            return;
        }

        var result = MessageBox.Show(this,
            $"Remove project \"{selected.Name}\"?",
            "Remove Project", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            ChangeProjects(() =>
            {
                _projectService.Remove(selected.Name);
                _settingsService.SetProjectRepo(selected.Name, "");
            });
        }
    }

    private void RenameProject_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is ProjectRow selected)
            MoveProject(selected, "Rename project",
                "Type a new name, or pick a project to move its notes into.",
                "Rename", startWith: selected.Name);
    }

    /// <summary>Rename and merge, and Remove for a project that still has notes: one dialog
    /// (it says what will happen before it is done), then MainViewModel.RenameProject.</summary>
    private void MoveProject(ProjectRow row, string heading, string lead, string action, string startWith)
    {
        var dialog = new RenameProjectWindow(_projects, row.Name, heading, lead, action, startWith) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        var notMoved = 0;
        ChangeProjects(() => notMoved = _main.RenameProject(row.Name, dialog.Target));
        ProjectList.SelectedItem = _projects.Rows.FirstOrDefault(r => ProjectCatalog.Same(r.Name, dialog.Target));
        if (notMoved > 0)
            MessageBox.Show(this,
                $"{ProjectRow.NotesCount(notMoved)} could not be changed just now: the sync tool may have " +
                $"{(notMoved == 1 ? "it" : "them")} open. Do the same again in a moment to finish.",
                heading, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BrowseProjectRepo_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectList.SelectedItem is not ProjectRow selected) return;

        var dialog = new OpenFolderDialog
        {
            Title = $"Select repo folder for {selected.Name} on this PC"
        };

        if (System.IO.Directory.Exists(selected.Repo))
            dialog.InitialDirectory = selected.Repo;

        if (dialog.ShowDialog(this) == true)
        {
            ChangeProjects(() => _settingsService.SetProjectRepo(selected.Name, dialog.FolderName));
        }
    }

    /// <summary>One change to the projects: the list every PC shares, or this PC's repo
    /// folder for one. ProjectService refuses to write over a list another PC is saving
    /// right now; then the user is told to try again.</summary>
    private void ChangeProjects(Action change)
    {
        try
        {
            change();
        }
        catch (System.IO.IOException ex)
        {
            MessageBox.Show(this, $"Nothing was changed.{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                "Projects", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        RefreshProjects();
    }

    /// <summary>Shows the project list as it is now. Changes go through ProjectService one
    /// at a time, so a project another PC added while this window was open is kept.</summary>
    private void RefreshProjects()
    {
        SettingsChanged?.Invoke();
        ProjectList.ItemsSource = _projects.Rows;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Close();
    }
}
