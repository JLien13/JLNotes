# installer/build.ps1 -- JL Notes installer builder.
#
# Two phases:
#   1. dotnet publish -> publish\  (the app and jln.exe; framework-dependent, win-x64)
#   2. ISCC.exe       -> installer\Output\JLNotes-Setup-<version>.exe
#
# Version is the single source of truth in src\JLNotes\JLNotes.csproj (<Version>);
# pass -Version to override.
#
# Usage:
#   pwsh -NoProfile -ExecutionPolicy Bypass -File installer\build.ps1
#   pwsh -NoProfile -ExecutionPolicy Bypass -File installer\build.ps1 -Version 1.1.0
#   pwsh -NoProfile -ExecutionPolicy Bypass -File installer\build.ps1 -SkipPublish
#   pwsh -NoProfile -ExecutionPolicy Bypass -File installer\build.ps1 -Release
#
# -Release also publishes a GitHub release (tag v<version>, the setup .exe as
# its asset) via the signed-in gh CLI. The in-app self-updater (UpdateService)
# reads "releases/latest" from the same repo, so a cut is not live for users
# until it has been published this way. Repo comes from <RepositoryUrl> in the
# csproj, the same single source the app reads.

[CmdletBinding()]
param(
    [string]$Version = "",
    [switch]$SkipPublish,
    [switch]$Release
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$RepoRoot  = Split-Path -Parent $PSScriptRoot
$Csproj    = Join-Path $RepoRoot "src\JLNotes\JLNotes.csproj"
$JlnCsproj = Join-Path $RepoRoot "src\jln\jln.csproj"
$PublishDir = Join-Path $RepoRoot "publish"
$Iss       = Join-Path $PSScriptRoot "JLNotes.iss"

# Resolve version from the csproj <Version> element unless given.
if (-not $Version) {
    if (-not (Test-Path $Csproj)) { throw "csproj not found at $Csproj -- pass -Version <X.Y.Z>." }
    $m = Select-String -Path $Csproj -Pattern '<Version>\s*([^<]+?)\s*</Version>' | Select-Object -First 1
    if ($m) { $Version = $m.Matches[0].Groups[1].Value } else { throw "No <Version> in $Csproj -- pass -Version <X.Y.Z>." }
}
Write-Host "==> Building JL Notes installer, version $Version" -ForegroundColor Cyan

# Phase 1: dotnet publish (matches README: framework-dependent, self-contained false).
if (-not $SkipPublish) {
    Write-Host "==> dotnet publish" -ForegroundColor Cyan
    # Start from an empty publish folder, as the DICOM Send and A1i connector builds do.
    # dotnet publish only adds and overwrites, and the installer ships the whole folder,
    # so a file an older build left there would ship too (tray.ico did, up to 1.3.7).
    if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }
    & dotnet publish $Csproj -c Release -r win-x64 --self-contained false -o $PublishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)" }
    # jln.exe, the notes command for Claude and other tools, ships beside the app.
    & dotnet publish $JlnCsproj -c Release -r win-x64 --self-contained false -o $PublishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish of jln failed (exit $LASTEXITCODE)" }
} else {
    Write-Host "==> Skipping publish (per -SkipPublish)" -ForegroundColor DarkGray
}
foreach ($exe in "JLNotes.exe", "jln.exe") {
    if (-not (Test-Path (Join-Path $PublishDir $exe))) {
        throw "publish\$exe not found. Run a publish first (drop -SkipPublish)."
    }
}

# Phase 2: ISCC. This PC keeps Inno Setup as a per-user install under LOCALAPPDATA.
$IsccCandidates = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
)
$Iscc = $IsccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $Iscc) {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $Iscc = $cmd.Source }
}
if (-not $Iscc) { throw "ISCC.exe not found. Install Inno Setup 6: winget install JRSoftware.InnoSetup" }

$OutputDir = Join-Path $PSScriptRoot "Output"
Write-Host "==> Compiling installer with $Iscc" -ForegroundColor Cyan
& $Iscc "/Qp" "/DMyAppVersion=$Version" "/O$OutputDir" $Iss
if ($LASTEXITCODE -ne 0) { throw "ISCC failed (exit $LASTEXITCODE)" }

$Setup = Join-Path $OutputDir "JLNotes-Setup-$Version.exe"
if (Test-Path $Setup) {
    Write-Host ""
    Write-Host "==> Done: $Setup" -ForegroundColor Green
    Get-Item $Setup | Format-Table Name, Length, LastWriteTime
} else {
    Write-Warning "Installer not found at expected path: $Setup"
}

# Phase 3 (opt-in): publish the GitHub release the in-app updater looks for.
if ($Release) {
    if (-not (Test-Path $Setup)) { throw "Nothing to release: $Setup missing." }
    $gh = Get-Command gh -ErrorAction SilentlyContinue
    if (-not $gh) { throw "gh CLI not found; cannot publish release" }

    $m = Select-String -Path $Csproj -Pattern '<RepositoryUrl>\s*https://github\.com/([^<\s]+?)(?:\.git)?\s*</RepositoryUrl>' | Select-Object -First 1
    if (-not $m) { throw "No <RepositoryUrl> in $Csproj; the updater and this publish step share it." }
    $Repo = $m.Matches[0].Groups[1].Value.TrimEnd('/')

    $tag = "v$Version"
    Write-Host "==> Publishing GitHub release $tag to $Repo" -ForegroundColor Cyan
    & gh release create $tag $Setup --repo $Repo --title "JL Notes $Version" --notes "JL Notes $Version" 2>$null
    if ($LASTEXITCODE -ne 0) {
        Write-Host "==> Release $tag already exists; uploading asset with --clobber" -ForegroundColor DarkGray
        & gh release upload $tag $Setup --repo $Repo --clobber
        if ($LASTEXITCODE -ne 0) { throw "gh release upload failed (exit $LASTEXITCODE)" }
    }
    Write-Host "==> Released: https://github.com/$Repo/releases/tag/$tag" -ForegroundColor Green
}
