<#
.SYNOPSIS
  Releases a new version of the Errors Daeva Kit: version bump, tests, commit, push, single-file build, GitHub
  release (asset DaevaKit.exe, digest checked) and, unless -NoInstall, the install on this PC.

.DESCRIPTION
  Stage the change first (git add <files>); the script adds only the version bump in src\App\DaevaKit.csproj.
  The exe is built in %TEMP%\DaevaKit-release\<version>, never in dist\ (the running kit lives there).
  Installing replaces dist\DaevaKit.exe the way the kit's own updater does (--install-update) and restarts the kit;
  it is skipped while Aion 2 runs. Works in Windows PowerShell 5.1 and PowerShell 7.

  -DryRun: the checks, the tests and a build of HEAD; changes nothing, publishes nothing, installs nothing.
  -AfterCommit: the version commit is pushed already but a later step failed: builds, releases and installs the
  version in DaevaKit.csproj without a new commit.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\kit\release.ps1 -Title "Softer sounds to pick from" `
    -CommitMessageFile msg.txt -NotesFile notes.md

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\kit\release.ps1 -DryRun
#>
param(
    # Release title after the version: "1.0.35: <Title>".
    [string]$Title,
    # The commit message (subject ends with the version in brackets, e.g. "... (1.0.35)").
    [string]$CommitMessageFile,
    # The release notes (Markdown, English, for the guild).
    [string]$NotesFile,
    # The new version; default: the current one with the last number + 1.
    [string]$Version,
    [switch]$NoInstall,
    [switch]$DryRun,
    [switch]$AfterCommit
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Set-Location $repo
$csproj = Join-Path $repo 'src\App\DaevaKit.csproj'
$dist = Join-Path $repo 'dist\DaevaKit.exe'
$gameNames = 'AION2', 'Aion2', 'AION2-Win64-Shipping', 'Aion2-Win64-Shipping' # as GameProcessLocator.ProcessNames

function Step([string]$text) { Write-Host ''; Write-Host "== $text" -ForegroundColor Cyan }

function Fail([string]$text) {
    Write-Host "STOP: $text" -ForegroundColor Red
    exit 1
}

# A native command that must succeed (its stderr, e.g. git's line-ending notes, is not an error).
function Run([string]$exe, [string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { Fail "$exe $($arguments -join ' ') failed (exit $LASTEXITCODE)" }
}

# A native command's output as text (stderr dropped).
function Out([string]$exe, [string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    $text = & $exe @arguments 2>$null
    return ($text | Out-String).Trim()
}

# ---- checks
Step 'Checks'
if (-not $DryRun) {
    if (-not $Title -or -not $NotesFile -or (-not $CommitMessageFile -and -not $AfterCommit)) {
        Fail 'needs -Title, -CommitMessageFile and -NotesFile (or -DryRun; -AfterCommit needs no -CommitMessageFile)'
    }
    foreach ($f in @($CommitMessageFile, $NotesFile) | Where-Object { $_ }) { if (-not (Test-Path $f)) { Fail "file not found: $f" } }
}
if ((Out git @('rev-parse', '--abbrev-ref', 'HEAD')) -ne 'main') { Fail 'not on the branch main' }
$email = Out git @('config', 'user.email')
if ($email -notlike '*@users.noreply.github.com') { Fail "commits would carry the address $email (the repo is public): use the GitHub noreply address" }
if (-not ((Out dotnet @('--list-sdks')) -match '(?m)^10\.')) { Fail 'no .NET 10 SDK on the PATH (dotnet --list-sdks); put the system dotnet (C:\Program Files\dotnet) first' }
Out gh @('auth', 'status') | Out-Null
if ($LASTEXITCODE -ne 0) { Fail 'gh is not logged in (gh auth login)' }
Run git @('fetch', '-q', 'origin')
if ((Out git @('rev-list', '--count', 'HEAD..origin/main')) -ne '0') { Fail 'origin/main has commits this copy does not have: pull first' }

$unstaged = Out git @('diff', '--name-only')
if ($unstaged) { Fail "changed but not staged (stage what belongs to the release, stash the rest):`n$unstaged" }
$staged = Out git @('diff', '--cached', '--name-only')
if (-not $DryRun -and -not $AfterCommit -and -not $staged) { Fail 'nothing staged: stage the change first (git add <files>)' }
if ($AfterCommit -and $staged) { Fail "-AfterCommit, but changes are staged:`n$staged" }
if ($AfterCommit -and (Out git @('rev-list', '--count', 'origin/main..HEAD')) -ne '0') { Fail '-AfterCommit, but HEAD is not pushed' }
if ($staged -match '(?m)^src/App/DaevaKit\.csproj\r?$') { Write-Host 'note: DaevaKit.csproj is staged; the script sets its version itself' -ForegroundColor Yellow }
$untracked = Out git @('ls-files', '--others', '--exclude-standard')
if ($untracked) { Write-Host "not in the release (untracked):`n$untracked" -ForegroundColor Yellow }
if ($staged) { Write-Host "in the release:`n$staged" }

# ---- version
$xml = [IO.File]::ReadAllText($csproj)
if ($xml -notmatch '<Version>(\d+)\.(\d+)\.(\d+)</Version>') { Fail 'no <Version>x.y.z</Version> in src\App\DaevaKit.csproj' }
$current = "$($Matches[1]).$($Matches[2]).$($Matches[3])"
if ($AfterCommit) { $Version = $current }
elseif (-not $Version) { $Version = "$($Matches[1]).$($Matches[2]).$([int]$Matches[3] + 1)" }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { Fail "version $Version is not x.y.z" }
if (-not $AfterCommit -and [version]$Version -le [version]$current) { Fail "version $Version must be higher than $current (the updater compares versions)" }
if (Out git @('ls-remote', '--tags', 'origin', "refs/tags/v$Version")) { Fail "the tag v$Version exists already" }
if ($CommitMessageFile -and -not $DryRun -and -not (Select-String -Path $CommitMessageFile -SimpleMatch $Version -Quiet)) {
    Write-Host "note: the commit message does not name $Version" -ForegroundColor Yellow
}
Write-Host $(if ($AfterCommit) { "version $Version (committed already)" } else { "version $current -> $Version" })

# ---- tests
Step 'Tests'
Run dotnet @('test', 'tests\CubeRadar.Tests', '-nologo', '-v', 'q')

# ---- commit and push
if (-not $DryRun -and -not $AfterCommit) {
    Step "Commit and push $Version"
    [IO.File]::WriteAllText($csproj, ($xml -replace '<Version>\d+\.\d+\.\d+</Version>', "<Version>$Version</Version>"))
    Run git @('add', 'src/App/DaevaKit.csproj')
    Run git @('commit', '-q', '-F', $CommitMessageFile)
    Run git @('push', '-q', 'origin', 'main')
}
$commit = Out git @('rev-parse', 'HEAD')
$built = if ($DryRun) { $current } else { $Version }

# ---- build (after the commit: the exe carries the commit hash in its version)
Step 'Build'
$out = Join-Path $env:TEMP ('DaevaKit-release\' + $(if ($DryRun) { 'dry-run' } else { $Version }))
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
Run dotnet @('publish', 'src\App\DaevaKit.csproj', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true',
    '-p:DebugType=none', '-o', $out, '-nologo', '-v', 'q')
$exe = Join-Path $out 'DaevaKit.exe'
$product = (Get-Item $exe).VersionInfo.ProductVersion
if ($product -ne "$built+$commit") { Fail "the exe says $product, expected $built+$commit" }
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
# it starts: write the built-in sounds and stop (a GUI exe, so wait for it explicitly)
$smoke = Join-Path $out 'smoke'
Start-Process -FilePath $exe -ArgumentList @('sounds', "`"$smoke`"") -Wait -WindowStyle Hidden
if (-not (Get-ChildItem $smoke -Filter *.wav -ErrorAction SilentlyContinue)) { Fail 'the built exe did not run (DaevaKit sounds wrote nothing)' }
Write-Host "exe     $exe"
Write-Host "version $product"
Write-Host "sha256  $hash"

if ($DryRun) {
    Step 'Dry run: nothing committed, pushed, released or installed'
    exit 0
}

# ---- GitHub release
Step "GitHub release v$Version"
Run gh @('release', 'create', "v$Version", $exe, '--target', $commit, '--title', "${Version}: $Title", '--notes-file', $NotesFile)
$release = (Out gh @('release', 'view', "v$Version", '--json', 'assets,url')) | ConvertFrom-Json
$asset = $release.assets | Where-Object { $_.name -eq 'DaevaKit.exe' }
if (-not $asset -or $asset.digest -ne "sha256:$hash") { Fail "the release's DaevaKit.exe is not the built one ($($asset.digest) vs sha256:$hash)" }
Write-Host "release $($release.url)"
Write-Host 'digest  matches the built exe'

# ---- install on this PC
$installed = 'no (-NoInstall)'
if (-not $NoInstall) {
    Step 'Install on this PC'
    if (Get-Process -Name $gameNames -ErrorAction SilentlyContinue) {
        $installed = "no: Aion 2 is running (the kit offers 'Install update $Version now' itself)"
    }
    else {
        $settings = Join-Path $env:APPDATA 'DaevaKit\settings.json'
        $backup = "$settings.before-$Version"
        if (Test-Path $settings) { Copy-Item $settings $backup -Force }
        $old = @(Get-Process -Name DaevaKit -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $dist })
        if (-not (Test-Path $dist)) {
            New-Item -ItemType Directory -Force (Split-Path $dist) | Out-Null
            Copy-Item $exe $dist
            Start-Process -FilePath $dist
        }
        else {
            # the new exe waits until the old kit has closed (its lock), puts itself in dist\ and starts from there;
            # started through explorer so it does not end with this shell
            $cmd = Join-Path $out 'install.cmd'
            [IO.File]::WriteAllText($cmd, "@echo off`r`n`"$exe`" --install-update `"$dist`"`r`n", [Text.Encoding]::ASCII)
            Start-Process -FilePath explorer.exe -ArgumentList "`"$cmd`""
            Start-Sleep -Seconds 5
            # closing the kit's window only hides it: end the old one
            foreach ($p in $old) { Stop-Process -Id $p.Id -Force }
        }
        $deadline = (Get-Date).AddSeconds(90)
        do {
            Start-Sleep -Seconds 2
            $running = Get-Process -Name DaevaKit -ErrorAction SilentlyContinue |
                Where-Object { $_.Path -eq $dist -and $old.Id -notcontains $_.Id }
        } until ($running -or (Get-Date) -gt $deadline)
        if (-not $running) { Fail "the new kit did not start within 90 s: start $dist by hand" }
        $now = (Get-Item $dist).VersionInfo.ProductVersion
        $distHash = (Get-FileHash $dist -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($now -ne $product -or $distHash -ne $hash) { Fail "dist\DaevaKit.exe is $now, not the released $product" }
        $same = (Test-Path $backup) -and ((Get-FileHash $settings).Hash -eq (Get-FileHash $backup).Hash)
        $installed = "yes, running (PID $(@($running)[0].Id)); settings " + $(if ($same) { 'unchanged' } else { 'CHANGED, backup' }) + " $backup"
    }
}

Step 'Done'
Write-Host "version   $Version"
Write-Host "commit    $commit"
Write-Host "release   $($release.url)"
Write-Host "sha256    $hash"
Write-Host "installed $installed"
