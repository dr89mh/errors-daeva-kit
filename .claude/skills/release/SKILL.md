---
name: release
description: Release a new Errors Daeva Kit version - version bump, tests, commit, push, GitHub release with DaevaKit.exe, install on this PC. Only when the user runs /release.
disable-model-invocation: true
argument-hint: "[title] [no install] [version x.y.z]"
---

# Release the Errors Daeva Kit

Running `/release` is the user's OK to commit, push, publish a GitHub release and restart the kit on this PC with
the new version. `tools/kit/release.ps1` does the mechanical part (checks, version bump, tests, commit, push, build,
release, digest check, install) and stops at the first problem with a `STOP:` line. Arguments: $ARGUMENTS

## 1. Pick what goes in

1. `git status --short` and `git diff --stat`: what changed. `git log --oneline v<last version>..HEAD` shows
   commits not released yet.
2. Nothing for the app changed: say so and stop.
3. Stage the files of the change by name: `git add <file> …`. Never `git add -A` or `git add .`.
4. Never stage captures (`*.pcapng`), settings files, logs or anything with other players' names. Files that look
   unrelated: ask first.

## 2. Write the texts

The kit and the repo are English only. Write both files into the session's scratch folder.

1. **Commit message**: subject = what changed for the user, then the version in brackets, e.g.
   `Ambush helper: Bloodlust only, no Insignia (1.0.34)`. A blank line, a short body with the why, then the
   attribution lines this session asks for.
2. **Release notes** (Markdown, for guild members): look at the last ones first
   (`gh release view --json body -q .body`). A bold first line with the gist, then 2 to 5 bullets: what they see and
   where it is in the kit, menu names in **bold**. No internals (opcodes, class names, file paths).
3. **Title**: short, e.g. `Softer sounds to pick from`. The script makes it `X.Y.Z: <title>`.

## 3. Run the script

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\kit\release.ps1 -Title "<title>" -CommitMessageFile <msg> -NotesFile <notes>
```

- Add `-NoInstall` when the user says not to install, `-Version x.y.z` for anything but the next patch version.
- One call with a 10-minute timeout; it takes about 2 to 4 minutes.
- It skips the install while Aion 2 runs (the kit then offers the update itself). It ends the running kit only to
  install the new one.
- `-DryRun` checks, tests and builds HEAD without changing anything: use it to try the script.

## 4. When it stops

- Before "Commit and push": fix the cause (or ask the user) and run it again.
- After the push (GitHub release or install failed): do NOT run it again as before, the version would go up twice.
  Fix the cause, then run it with `-AfterCommit -Title "<title>" -NotesFile <notes>`: it builds, releases and
  installs the version that is committed already.
- Release done, install failed: the user can install from the kit (menu: **Install update X.Y.Z now**).

## 5. Report

Tell the user (in their language): version, release link, that the digest matches, installed yes/no (and why not),
settings unchanged or not. The script's last block (`== Done`) has all of it.
