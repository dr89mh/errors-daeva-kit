# Cube radar: technical notes

How the radar finds the cubes, and how to make and analyse recordings. How to use it is in the
[guide](GUIDE.md), all protocol findings with evidence are in [FINDINGS.md](FINDINGS.md).

The radar uses Npcap to read the server→client traffic of **Aion 2 (Global)**, like Wireshark: no memory reading, no
injection, nothing is sent to the game. Only in arrow mode (and while its settings window is open) does it also read
the pixels of the minimap (like a screenshot) to work out the direction the camera is facing.

Status: the Hidden Cube is identified in Verteron (templates 1200039, 1200040, 1200041 and 1201756, send radius
≈ 100 m). The own position comes from four event-bound sources.

## Code layout

| Path | Contents |
|---|---|
| `src/Core` | Capture (Npcap/SharpPcap), flow detection, TCP reassembly, framing/LZ4 (derived from cyberbadger6969/aion2-dps-meter, GPL-3.0), pcapng writer, JSONL dump, census; the shared core of all modules |
| `src/Core/Radar` | `RadarEngine` (cube state, own ID/position, ring fix, template learning, enemies), SQLite store, spot index |
| `src/Core/Minimap` | `ViewConeDetector`: camera view direction from the minimap's view cone (arrow mode, [M1](FINDINGS.md#minimap-camera-view-direction-screen-not-network)) |
| `src/Radar` | the module in the kit (`RadarModule`), overlay, arrow, settings, sound; the commands behind `DaevaKit radar …` |
| `src/Radar/config/opcodes.json` | opcode names with their evidence status, so patches can be caught without code changes |
| `src/Radar/config/cubes.json` | cube signature: templates per zone, opening item, measured send radius |
| `src/Radar/config/radar.json` | the radar's opcodes, self-check, north axis, hold times, path to the optional spot list |
| `tests/CubeRadar.Tests` | xunit: synthetic framing tests, pcapng round trip, real stream fixtures, radar engine |
| `fixtures/` | real stream excerpts (hex) with the expected frames |
| `tools/radar` | Python (stdlib only): `a2wire.py` (independent decoder), `census.py`, `crosscheck.py`, `make_fixture.py`, `objects.py` (object life cycle per template), `radius.py` (send radius), `selfscan.py` (f32 triplet scan for the own position), `selftrack.py` (own position track, CSV/SVG), `ringfix.py` (fallback estimate) |

## In the kit

- The kit passes every packet to the radar while it is switched on; the radar reassembles its own stream from them
  and feeds the `RadarEngine`.
- Live, every session writes `%LOCALAPPDATA%\CubeRadar\captures\radar_<date_time>\` with `raw.pcapng`,
  `markers.jsonl`, `census.json` and `radar.log`. Sessions older than `CaptureKeepDays` (default 7, `0` = never) are
  deleted by the radar when it is switched on and every 6 hours after that.
- Every sighting goes into `%LOCALAPPDATA%\CubeRadar\data\radar.db`, the settings into `data\settings.json`.
- The built-in configuration is unpacked to `%LOCALAPPDATA%\CubeRadar\app\<version>\config`. A file of your own in
  `%LOCALAPPDATA%\CubeRadar\config\` (e.g. `radar.json` with new opcodes after a patch) takes precedence.
- **Self-check:** If expected packets stay away (for example after a patch), a note with ⚠ appears on the radar card
  in the kit window.
- **Other zones:** If an object is opened with the cube key, or stands exactly on a known spot, the radar learns its
  template as a cube template.
- **Admin rights:** With "Hide in menus (while the mouse pointer is visible)" and "Start with admin rights so Alt is
  recognised" on, the kit restarts itself with admin rights, so the overlay can see whether `Alt` is held in the game
  (which runs as administrator). For this it only reads the Windows window, mouse pointer and key state.

To test without the game: `DaevaKit replay <session>\raw.pcapng --only radar --speed 5`. During a replay the radar
writes its log to `%TEMP%\cuberadar_replay_<time>.log` and the sightings to a throwaway database.

## Enemy faction and PvP/Abyss ranks (test version)

- Only players of the reliably detected enemy faction show as enemies; no guessed entity or server assignments.
- Set your own faction under **⚙ → Enemies → Own faction**. "Automatic (own character)" needs a packet about your own
  character, which can still be missing if the radar starts in the middle of a session.
- Unknown packet variants show **"rank unknown"**. No web profiles are queried.
- After 10 s without a position update the live dot disappears; the list marks old positions. Enemies that were
  removed or killed, and contacts from before a teleport, are dropped.

| Code | PvP/Abyss rank | On the marker |
|---:|---|:---:|
| 19 | Trainee | T |
| 18 | Ninth-Class Soldier * | 9 |
| 17 | Eighth-Class Soldier | 8 |
| 16 | Seventh-Class Soldier | 7 |
| 15 | Sixth-Class Soldier | 6 |
| 14 | Fifth-Class Soldier | 5 |
| 13 | Fourth-Class Soldier * | 4 |
| 12 | Third-Class Soldier * | 3 |
| 11 | Second-Class Soldier * | 2 |
| 10 | First-Class Soldier * | 1 |

`*` = derived from the counting order, not yet confirmed by a screenshot.

## Recording

The commands run in a Command Prompt (cmd). With `start /wait` it waits until the recording is finished; switch the
radar module in the kit off first.

```
start /wait DaevaKit radar dump live                  until "q" + Enter or Ctrl+C
start /wait DaevaKit radar dump live --seconds 120
```

Options of `dump live`:

```
--out DIR          session root (default: %LOCALAPPDATA%\CubeRadar\captures)
--device NAME      force an Npcap adapter (see DaevaKit radar devices); default: the one carrying the game
--seconds N        stop after N seconds (default: until 'q' or Ctrl+C)
--hotkeys SPEC     marker hotkeys (default: the table below)
--no-hotkeys       console markers only
--no-beep          no confirmation beep for markers
--no-heartbeat     leave heartbeat frames out of frames.jsonl (still counted)
--no-embedded      do not look for LZ4 bundles inside packet bodies
```

Each recording goes to `%LOCALAPPDATA%\CubeRadar\captures\<date_time>\`:
- `raw.pcapng`: raw packets for replays and Wireshark
- `frames.jsonl`: every decoded frame
- `markers.jsonl`: the markers you set
- `census.json` and `census.txt`: opcode census and stream health

**Markers** (a confirmation beep per key):

| Hotkey (global, also in the game) | Marker |
|---|---|
| Ctrl+Shift+F5 | `cube_visible` (cube visible) |
| Ctrl+Shift+F6 | `cube_opened` (cube opened) |
| Ctrl+Shift+F7 | `cube_out_of_sight` (cube out of view) |
| Ctrl+Shift+F8 | `cube_back` (back in view / back) |
| Ctrl+Shift+F9 | `note` (general marker) |

In the console, Enter sets a marker, optionally with text. `1`–`5` match the hotkeys, `q` ends the recording.
Use `--hotkeys "ctrl+alt+F1=cube_visible,…"` for other keys.

The recordings contain the game traffic **including character names and chat**: do not upload them anywhere public.

## Analysis

```
DaevaKit radar dump <session>\raw.pcapng     replay -> raw.replay.jsonl (markers.jsonl is merged in)
DaevaKit radar census <session>\raw.pcapng
python tools\radar\census.py <session>\frames.jsonl
python tools\radar\crosscheck.py <session>\raw.pcapng <session>\frames.jsonl
```

`dump` and `census` write the census as `raw.replay.census.json` and `raw.replay.census.txt` next to the file.
`dump` also takes `--out DIR` (output folder), `--markers FILE` (a marker file from somewhere else), `--no-heartbeat`
and `--no-embedded`.

Other commands:

```
DaevaKit radar devices                          list Npcap adapters
DaevaKit radar conns                            the Aion 2 processes and their TCP connections
DaevaKit radar minimap <png|folder> [options]   camera direction from the minimap's view cone on screenshots
                                                (arrow mode); --find, --center X,Y, --radius R, --arrow-png FILE
DaevaKit radar --version                        print the version
```

### frames.jsonl

One JSON object per line. `t` is Unix ms: the capture clock for packets, the wall clock for markers.

- `frame`: `n` (running number), `t`, `flow`, `src` (`top` | `lz4` | `emb`), `depth`, `path`, `op` (wire bytes as
  hex), `name`, `len` (body), `wire` (frame including the varint), `flag` (optional) and `hex` (body without the
  opcode).
  - `path` describes the nesting: `B3.0/B4.2` is the third frame in bundle 4, and bundle 4 is itself the first frame
    of bundle 3. `E7.0` stands for a bundle that was embedded in the body of another packet.
- `bundle`: `id`, `src`, `depth`, `path`, `host`, `raw`, `zlen`, `out`, `ok`
- `marker`: `t`, `local`, `label`, `text`, `via`
- also `session`, `flow`, `gap`, `stats`

## License

GPL-3.0, because parts are taken from cyberbadger6969/aion2-dps-meter. Derived files are marked in their header
comment.
