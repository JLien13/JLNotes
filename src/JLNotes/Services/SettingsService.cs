using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using JLNotes.Models;

namespace JLNotes.Services;

public class SettingsService
{
    private readonly string _settingsPath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public SettingsService(string baseDir)
    {
        _settingsPath = Path.Combine(baseDir, "settings.json");
    }

    /// <summary>True once settings.json exists on disk — i.e. this is NOT a
    /// first run. Lets callers apply first-install defaults exactly once.</summary>
    public bool Exists => File.Exists(_settingsPath);

    public AppSettings Load()
    {
        if (!File.Exists(_settingsPath))
            return new AppSettings();

        var json = File.ReadAllText(_settingsPath);
        return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_settingsPath, json);
    }

    /// <summary>Sets this PC's repo folder for a project; "" clears it.</summary>
    public void SetProjectRepo(string project, string folder)
    {
        var settings = Load();
        SetRepo(settings.ProjectRepos, project, folder);
        Save(settings);
    }

    /// <summary>A project took a new name (Settings > Projects > Rename): this PC's repo
    /// folder for it is <paramref name="folder"/>, kept under the new name only. Renamed to
    /// no project (""), it keeps none.</summary>
    public void RenameProjectRepo(string from, string to, string folder)
    {
        var settings = Load();
        SetRepo(settings.ProjectRepos, from, "");
        if (to.Length > 0)
            SetRepo(settings.ProjectRepos, to, folder);
        Save(settings);
    }

    // Every spelling of the project goes first, so the one written is the one kept.
    private static void SetRepo(Dictionary<string, string> repos, string project, string folder)
    {
        foreach (var spelling in repos.Keys.Where(name => ProjectCatalog.Same(name, project)).ToList())
            repos.Remove(spelling);
        if (!string.IsNullOrWhiteSpace(folder))
            repos[project] = folder;
    }

    // The HKCU Run value is the single source of truth for auto-start; the
    // installer's optional "startupicon" task writes the same value name.
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "JLNotes";

    public bool GetAutoStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
        return key?.GetValue(RunValueName) != null;
    }

    public void SetAutoStart(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);

        if (key == null) return;

        if (enabled)
        {
            var exePath = Environment.ProcessPath ?? "";
            key.SetValue(RunValueName, $"\"{exePath}\" --minimized");
        }
        else
        {
            key.DeleteValue(RunValueName, false);
        }
    }
}
