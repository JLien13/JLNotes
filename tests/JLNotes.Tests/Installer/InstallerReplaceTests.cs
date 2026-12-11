using System.IO;
using System.Text.RegularExpressions;

namespace JLNotes.Tests.Installer;

// How a new version replaces the old one. The installer is built from an empty publish
// folder, so it ships only what this build made, and Setup lays the new files down only
// once Windows has let go of the app it stopped. Both are what the other installers of
// ours do. The scripts are read as text here: nothing is built, installed or started.
public class InstallerReplaceTests
{
    private static readonly string InstallerDir = InstallerLaunchTests.InstallerDir;

    // dotnet publish only adds and overwrites, and the installer ships the whole publish
    // folder, so a file an older build left there ships too. tray.ico did, up to 1.3.7.
    [Fact]
    public void TheBuild_EmptiesThePublishFolder_BeforeItPublishes()
    {
        var build = File.ReadAllText(Path.Combine(InstallerDir, "build.ps1"));
        var publishing = build.IndexOf("if (-not $SkipPublish) {");
        var publish = build.IndexOf("& dotnet publish");
        Assert.True(publishing >= 0 && publish > publishing, "build.ps1 no longer publishes inside its -SkipPublish switch");

        // Only when it publishes (-SkipPublish reuses the folder), and before it does.
        var empty = build.IndexOf("if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }");
        Assert.InRange(empty, publishing, publish);
    }

    // After the kill Windows can hold the exe a moment longer, and a silent update that
    // finds it held can fail. So Setup waits until the exe is free, up to a limit, where it
    // used to wait a fixed 0.6 s.
    [Fact]
    public void StoppingTheApp_WaitsUntilWindowsLetsGoOfItsExe()
    {
        var code = File.ReadAllText(Path.Combine(InstallerDir, "JLNotes.iss"));

        var stop = Body(code, "procedure StopApp(");
        Assert.Contains("taskkill /F /IM {#MyAppExeName} /T", stop);
        Assert.EndsWith("WaitForFileFree(ExpandConstant('{app}\\{#MyAppExeName}'));", stop.TrimEnd());
        Assert.DoesNotContain("Sleep(", stop);

        Assert.Contains("while not IsFileFree(FileName) do", Body(code, "procedure WaitForFileFree("));
        Assert.Contains("CreateFileW(FileName, GENERIC_READ, 0, 0, OPEN_EXISTING, 0, 0)", Body(code, "function IsFileFree("));
        var limit = Regex.Match(code, @"FILE_FREE_WAIT_MS = (\d+);");
        Assert.True(limit.Success, "no FILE_FREE_WAIT_MS");
        Assert.InRange(int.Parse(limit.Groups[1].Value), 1, 30000);
    }

    /// <summary>A [Code] routine, from its header to its closing end;.</summary>
    private static string Body(string text, string header)
    {
        var at = text.IndexOf(header);
        Assert.True(at >= 0, $"no {header}");
        return text[at..text.IndexOf("\nend;", at)];
    }
}
