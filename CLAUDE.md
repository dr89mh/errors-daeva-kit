# Errors Daeva Kit

A Windows app for the guild Error in Aion 2 (Global): DPS meter, raid announcer, cube radar, ping, character tracker,
party list, damage numbers, the buff alerts (once the Ambush helper) and the skill cooldowns, each a module that can be
switched on and off. It only reads the game's network traffic (SharpPcap/Npcap). It never writes to the game and never
presses keys.

## Layout

- `src/App`: the kit (WinForms, `DaevaKit.exe`), its modules, quick bar and updater. The version is in
  `src/App/DaevaKit.csproj`.
- `src/Kit`: shared kit code (module interface, game counters, party, sharing).
- `src/Core`: capture, protocol (`Protocol/Opcodes.cs`; `src/Meter/opcodes.json` is embedded here) and audio.
- `src/Meter`, `src/Ansager`, `src/Radar`: the DPS meter, raid announcer and cube radar (once separate apps).
- `tests/CubeRadar.Tests`: xUnit. It links source files of the other projects, because WinForms projects cannot be
  referenced.
- `tools/`: data and icon generators (Python, PowerShell) and `tools/kit/release.ps1`.
- `server/upload-worker`: the Cloudflare worker for shared reports and logs (deploy: see `wrangler.toml`).
- `docs/`: user docs and pictures per module.

## Build and test

- Needs the .NET 10 SDK. If `dotnet --list-sdks` shows no 10.x, another dotnet comes first in PATH.
- Build: `dotnet build src/App/DaevaKit.csproj`. Tests: `dotnet test tests/CubeRadar.Tests` (about 430, seconds).
- The UI has no unit tests. Dev commands render it as pictures without a window: `DaevaKit hub-preview <png>` (the
  kit window), `ambush-preview`, `buffs-window-preview`, `bar-preview`, `party-preview`, `combat-preview`,
  `checklist-preview`, `report-preview`, `cooldowns-preview` (`--pcap <pcap> --at <s>`: the icons at a moment),
  `cooldowns-window-preview`, and `meter preview`.
  `DaevaKit menus` lists the menus of switched-off modules. `DaevaKit` without arguments shows all commands.
- `DaevaKit replay <file.pcapng> [--speed N] [--only meter,ansager,…]` plays a recording through the modules. Replays
  and window tests can write the modules' settings in `%APPDATA%`: back those files up first.

## Before a change counts as done

1. Tests green.
2. Meter, announcer, buff alerts or protocol changed: run the old exe and the new build over real recordings and
   compare. Only the intended change may differ.
   - `DaevaKit meter report <pcap> --diag` (also `--deaths`, `--buffs` when those changed)
   - `DaevaKit ansager analyze <pcap>`
   - `DaevaKit meter skillprobe <pcap> --ambush` (Bloodlust); `DaevaKit ambush-preview <png> --pcap <pcap> --at <s>` (the
     box at a moment); `DaevaKit meter stackprobe <pcap…>` lists every class's own buffs and stacks;
     `DaevaKit meter cdprobe <pcap…> [--trace <family>] [--casts]` the skill cooldowns and uses as the icons see them
3. Overlays: compare a rendered picture or a live screenshot with the recording, not only the numbers.

## Rules

- English only in the app, README and docs.
- Pictures in docs are anonymous: no real player names.
- Never commit recordings (`*.pcapng`) or anything else with other players' names.
- The repo stores LF (`.gitattributes`; `.cmd` and `.ps1` are CRLF in the working copy).
- Commits use the GitHub noreply address (the repo is public).
- Releases go through `/release` (`tools/kit/release.ps1`): versions only go up, the release asset is `DaevaKit.exe`
  (the updater looks for it), and a release always comes with its commit and push.
- Never build into or overwrite `dist/` while the kit runs from there. The script installs through
  `--install-update`, like the kit's own updater.
- The kit only reads and shows. No automated input (no auto-pressed skills): that is a ban risk for the guild.
- Never read other programs' credential or key files, also not those of other Aion overlays.
