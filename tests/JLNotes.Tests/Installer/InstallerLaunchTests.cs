using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace JLNotes.Tests.Installer;

// How Setup starts JL Notes after an install. Setup runs under Windows' Redirection
// Guard, and a program Setup starts itself inherits the guard and Setup's environment
// and hands both to everything it starts. So Setup never starts the app as its own
// child: installer\Launch.iss hands Explorer a shortcut to it, the way a person opens
// it from the Start menu. Launch.iss is a copy of the file every installer shares.
// The scripts are read as text here: nothing is compiled, installed or started.
public class InstallerLaunchTests
{
    // The shared launch file: SHA-256 with its line ends as LF. A new copy brings a new value.
    private const string SharedLaunchFile = "2897656fc0815551e858df0e5543d8de332d1cfd9927fba04eca21c21c0874cf";

    internal static readonly string InstallerDir = FindInstallerDir();
    private static readonly string Script = Path.Combine(InstallerDir, "JLNotes.iss");
    private static readonly string LaunchFile = Path.Combine(InstallerDir, "Launch.iss");
    private static readonly string[] Scripts = Directory.GetFiles(InstallerDir, "*.iss", SearchOption.AllDirectories);

    private static string FindInstallerDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "JLNotes.slnx")))
                return Path.Combine(dir.FullName, "installer");
        throw new DirectoryNotFoundException($"No JLNotes.slnx above {AppContext.BaseDirectory}");
    }

    /// <summary>One file's lines, without blank lines and comments.</summary>
    private static List<string> OwnLines(string path) =>
        File.ReadLines(path).Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith(';') && !line.StartsWith("//"))
            .ToList();

    /// <summary>A script as the compiler reads it: each #include replaced by the file it names.</summary>
    private static List<string> Lines(string path)
    {
        var lines = new List<string>();
        foreach (var line in OwnLines(path))
        {
            var include = Regex.Match(line, "^#include \"(.+)\"$");
            if (include.Success)
                lines.AddRange(Lines(Path.Combine(Path.GetDirectoryName(path)!, include.Groups[1].Value)));
            else
                lines.Add(line);
        }
        return lines;
    }

    /// <summary>The entries of one section, a line continued with \ joined to its start.</summary>
    private static List<string> Entries(List<string> lines, string section)
    {
        var found = new List<string>();
        var inside = false;
        var entry = "";
        foreach (var line in lines)
        {
            if (line.StartsWith('[') && line.EndsWith(']'))
                inside = line.Equals($"[{section}]", StringComparison.OrdinalIgnoreCase);
            else if (inside && !line.StartsWith('#'))
            {
                entry += line.TrimEnd('\\').Trim() + " ";
                if (line.EndsWith('\\')) continue;
                found.Add(entry.Trim());
                entry = "";
            }
        }
        return found;
    }

    /// <summary>A [Run] line that leaves a program running or opens something for the
    /// person. A step Setup runs and waits for (the .NET runtime) is not one.</summary>
    private static bool StartsSomething(string entry) =>
        Regex.IsMatch(entry, @"\bFlags:[^;]*\b(nowait|postinstall|shellexec)\b");

    [Fact]
    public void TheLaunchFile_IsTheSharedOne_NotEdited()
    {
        // Latin1 turns every byte into one character and back, so only the line ends change.
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(LaunchFile)).Replace("\r\n", "\n");

        Assert.Equal(SharedLaunchFile, Convert.ToHexStringLower(SHA256.HashData(Encoding.Latin1.GetBytes(text))));
    }

    [Fact]
    public void Setup_StartsNothingAsItsOwnChild()
    {
        foreach (var script in Scripts)
        {
            var lines = Lines(script);
            // What a start line may begin with: a name defined through ViaExplorer, which
            // hands Explorer a shortcut. StartApp, the app's own shortcut, is one of them.
            var viaExplorer = lines.Select(line => Regex.Match(line, @"^#define (\w+) ViaExplorer\("))
                .Where(define => define.Success)
                .Select(define => "{#" + define.Groups[1].Value + "};")
                .ToList();

            foreach (var entry in Entries(lines, "Run").Where(StartsSomething))
            {
                Assert.True(viaExplorer.Any(entry.StartsWith), $"{Path.GetFileName(script)} starts this itself: {entry}");
                Assert.DoesNotContain("{app}", entry);
            }
        }
    }

    [Fact]
    public void TheScript_IncludesTheLaunchFileOnce_AndSetsOneOption()
    {
        var own = OwnLines(Script);
        var include = own.IndexOf("#include \"Launch.iss\"");
        Assert.True(include >= 0, "JLNotes.iss does not include Launch.iss");
        Assert.Single(own, line => line.StartsWith("#include") && line.Contains("Launch.iss"));

        // The launch file builds on these two, so they come first.
        Assert.InRange(own.FindIndex(line => line.StartsWith("#define MyAppName ")), 0, include);
        Assert.InRange(own.FindIndex(line => line.StartsWith("#define MyAppExeName ")), 0, include);

        // Of the file's four options JL Notes sets one: a silent run shows the app again
        // only when the app was running and its own updater asked (/RELAUNCHVISIBLE=1).
        var options = own.Where(line => Regex.IsMatch(line, @"^#define (MyLaunchExeName|MyLaunchLabel|MyLaunchCheck|MySilentStart)\b")).ToList();
        Assert.Equal(new[] { "#define MySilentStart \"WasAppRunningAtStart and RelaunchVisible\"" }, options);
        Assert.True(own.IndexOf(options[0]) < include, "MySilentStart is set after the #include, too late to count");
    }

    [Fact]
    public void AnyOtherSilentUpgrade_BringsTheAppBackInTheTray_ThroughASecondShortcut()
    {
        var own = OwnLines(Script);

        // Explorer cannot pass an option to a program, so a second shortcut carries
        // --minimized, and the start line names that same shortcut.
        Assert.Contains("Name: \"{app}\\{#MyAppName} (in the tray)\"; Filename: \"{app}\\{#MyAppExeName}\"; Parameters: \"--minimized\"",
            Entries(own, "Icons"));
        Assert.Contains("#define StartInTray ViaExplorer('{app}\\' + MyAppName + ' (in the tray).lnk')", own);

        // The script's only start line of its own. The Launch box and the app shown
        // again after its own update are the launch file's two lines.
        Assert.Equal(new[] { "{#StartInTray}; Flags: nowait skipifnotsilent; Check: WasAppRunningAtStart and not RelaunchVisible" },
            Entries(own, "Run").Where(StartsSomething));
    }

    [Fact]
    public void Setup_KeepsItsOwnGuard()
    {
        foreach (var script in Scripts)
            Assert.DoesNotContain(OwnLines(script), line => line.StartsWith("RedirectionGuard", StringComparison.OrdinalIgnoreCase));
    }

    // A shortcut keeps the icon path it was made with, and so does every taskbar pin
    // made from it: a path to a file that is not there draws a blank page. So an icon a
    // shortcut names is either its own program's or a file Setup lays down by name. A
    // file that only comes in with a wildcard (the publish folder) does not count: it
    // is there only when the build folder happens to hold it. 1.3.8 to 1.4.1 shipped
    // without tray.ico that way, and a fresh install showed a blank taskbar icon.
    [Fact]
    public void EveryShortcutIcon_IsAFileSetupInstallsByName()
    {
        foreach (var script in Scripts)
        {
            var lines = Lines(script);
            var installed = Entries(lines, "Files")
                .Select(entry => (Source: Field(entry, "Source"), DestDir: Field(entry, "DestDir"), DestName: Field(entry, "DestName")))
                .Where(file => file.Source != null && file.DestDir != null && !file.Source.Contains('*'))
                .Select(file => file.DestDir + "\\" + (file.DestName ?? Path.GetFileName(file.Source)))
                .ToList();

            foreach (var entry in Entries(lines, "Icons"))
            {
                var icon = Field(entry, "IconFilename");
                if (icon == null || icon == Field(entry, "Filename")) continue; // the program's own icon
                Assert.True(installed.Contains(icon, StringComparer.OrdinalIgnoreCase),
                    $"{Path.GetFileName(script)} names an icon Setup does not install by name: {entry}");
            }
        }
    }

    /// <summary>One parameter of an entry, such as Source: "..."; null when the entry has none.</summary>
    private static string? Field(string entry, string name)
    {
        var match = Regex.Match(entry, $@"(?:^|;)\s*{name}:\s*""([^""]*)""");
        return match.Success ? match.Groups[1].Value : null;
    }
}
