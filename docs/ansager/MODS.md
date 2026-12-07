# Boss mods: format

A boss mod is a JSON file (comments with `//` are allowed). Built in are `src/Ansager/mods/ludra.json` and the learned
timers `src/Ansager/mods/dungeon-timers.json`. Your own or newer files go in `%APPDATA%\RaidAnsager\mods` or in `mods\`
next to `DaevaKit.exe`. Per `id` the highest `version` wins. On a tie the file wins over the built-in copy.
`DaevaKit ansager check` reports errors.

```jsonc
{
  "id": "ludra",                   // unique; same id = newer version of the same mod
  "name": "Sanctuary: Eternal Ludra",
  "version": "2026-11-08",         // sortable; higher = wins
  "zones": [600082],               // active only in these zones (empty = everywhere)
  "bosses": [
    {
      "id": "rahu",
      "name": "Isolation Specialist Rahu",
      "npc": [2301006],            // NPC codes of the boss
      "resetAfter": 45,            // seconds without combat → reset/wipe
      "onKill": "{boss} defeated", // "" = silent
      "triggers": [ /* see below */ ]
    }
  ]
}
```

## Triggers

| Field | Meaning |
|---|---|
| `name` | label (shows up in the fight log) |
| `on` | `pull`, `cast`, `hit`, `hp`, `buff`, `spawn`, `death` |
| `skill` | skill IDs for `cast` (start of the skill) and `hit` (hit) |
| `npc` | NPC codes for `spawn`/`death`; for `cast`/`hit` only when this NPC casts (default: any NPC) |
| `buff` | buff IDs for `buff` |
| `below` | `hp`: once per pull, as soon as the boss drops below this percentage |
| `target` | `any` (default), `me` (you are the target), `notme`, `player`, `boss` |
| `minStack` | `buff`: only from this many stacks |
| `phase` | only active in this phase (a pull starts with phase 1) |
| `setPhase` | sets the phase |
| `say` | spoken text |
| `show` | text on the overlay (default: like `say`) |
| `color` | colour of the overlay text, e.g. `#FF5050` |
| `sound` | `alarm` (interrupts running callouts), `info`, `none` |
| `showSeconds` | how long the text stays on the overlay (default 4) |
| `delay` | seconds until the callout (e.g. "get out now" after the wind-up) |
| `cooldown` | seconds during which the trigger does not fire again (default 3; a cast on several targets sends several packets) |
| `once` | only once per pull |
| `roles` | only for these roles: `tank`, `heiler` (healer), `dd` (damage) |
| `bar` | countdown bar: `{ "text": "Next bomb", "in": 30, "warn": 5, "warnSay": "{text} in {warn}", "endSay": "" }` |
| `cancelBar` | removes the bar with this text |
| `verified` | `false` = skill ID not yet seen in our own recordings. Only verified triggers recognise a boss when you join in the middle of a fight |
| `note` | note, not called out |

**Texts:** `say`, `show`, `onKill` and the texts in `bar` can be a plain string or an object per language:
`"say": { "en": "Spread out", "de": "Verteilen" }`. The kit speaks English and takes `"en"`, so write English texts; a
plain string is enough. `"de"` is optional. An object without `"en"` falls back to its first entry. Boss names come
from the English game data by themselves; `name` is only the fallback. The draft mods from `analyze` write the skill
names in both languages (`"en"` and `"de"`).

Placeholders in `say`/`show`/`bar.text`: `{boss}`, `{skill}` (in-game name of the skill), `{target}` (name of the
target, or "you"), `{stack}`, `{hp}`, `{npc}`, `{phase}`.

## Examples

```jsonc
// callout at the cast and a bar until the next use
{ "name": "Purple bomb", "on": "cast", "skill": [1803010], "say": "Bomb on {target}", "sound": "alarm",
  "bar": { "text": "Next bomb", "in": 30, "warn": 5 } }

// debuff on you from 2 stacks
{ "name": "Poison", "on": "buff", "buff": [123456], "target": "me", "minStack": 2, "say": "Two stacks, get out", "sound": "alarm" }

// phase change at 50 %, after it other triggers with "phase": 2
{ "name": "Phase 2", "on": "hp", "below": 50, "setPhase": 2, "say": "Phase two" }

// "jump now" only 2 seconds after the skill starts
{ "name": "Wave", "on": "cast", "skill": [1800060], "delay": 2, "say": "Jump now", "sound": "alarm" }
```

## Countdown timers from many logs

**Collecting:** The members upload their fight logs through the menu (**Upload logs for the timers**) to the upload
service `server/upload-worker`. `DaevaKit ansager collect` downloads all new uploads to `%APPDATA%\RaidAnsager\uploads`
and then runs the analysis over these uploads and your own fight logs. `--delete` removes the collected uploads from
the service, `--no-analysis` only downloads. The admin token is read from `%APPDATA%\RaidAnsager\admin-token.txt` and
never belongs in the repo. The kit's other shares (problem reports, DPS test results) come through the same service;
collect puts them apart in `%APPDATA%\DaevaKit\shared\<kind>`, and `DaevaKit shared` lists them.

`DaevaKit ansager analyze` takes recordings, and also fight logs (`.jsonl`), whole folders and the members' zip
exports. The same pull from several members (same boss, start ±15 s) counts once. For every boss skill it measures:

- **Cooldown:** the gap between two uses,
- **After the pull:** the time of the first use,
- **After skill Y:** a fixed gap after another boss skill. It is rated by the smaller of the two values "how many
  casts of X it explains" and "how often Y is really followed by X".

A timer needs at least 4 samples, 75 % hits (±1 s or ±12 %) and 3 s of warning. Marked skills come first (Ctrl+Alt+K,
`MARK`), then deadly ones (the last hit before a death, `TOD`), then those that often hit (`HITME`). `summary.txt` has
the skill table of every boss, `predictions.txt` lists all skills with the three values, and `dungeon-timers.json` is
the finished mod (at most 4 skills per boss). Each of its triggers has an English `note`: how often the skill came,
`M`/`K`/`H` (marked by players, killed someone, hits on the recording player) and the measured gap with its hit rate.
Check it, adjust the texts, put it in `src/Ansager/mods/` and ship it with the next release of the kit.

## Where the IDs come from

`DaevaKit ansager analyze <recording.pcapng>` writes a log for every pull with all casts (skill ID + in-game name),
buffs (buff ID, source), adds (NPC code), HP history and deaths. It also writes a draft mod (`draft_zone<zone>.json`)
with one trigger per boss skill. Regular skills already get a bar with the measured gap there. Each trigger has an
English `note` with what was measured: casts and pulls, the first cast after the pull, the gaps, how long after the
cast it hits, and whether it comes regularly (→ bar) or in series (→ only once per 20 s). Shorten the draft, write the
callout texts, raise `version`, done. `DaevaKit ansager preview <recording> --mod <file>` shows whether the mod sounds
as intended: it writes `callouts.txt` and overlay images, without any sound.
