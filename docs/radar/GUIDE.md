# Cube radar

A module of the [Errors Daeva Kit](../../README.md).

The cube radar shows on a small mini radar over the game where Hidden Cubes are right now: distance, direction and
height. It only reads the network traffic of Aion 2 passively (like Wireshark). It reads no memory, changes nothing in
the game, sends nothing to the game and does not go online. Technical details are in [TECHNICAL.md](TECHNICAL.md).

> **Warning:** According to another tool author, NCSOFT support treats software that reads game data as a breach of
> the terms of service. Use at your own risk.

## 1. Switching it on

- The kit must be installed, with Npcap (see the [main page](../../README.md)).
- Aion 2 **Global** in **windowed or borderless fullscreen mode**. Windows cannot draw anything over exclusive
  fullscreen.
- In the kit window, flip the switch on the **Cube radar** card (it is off at the first start), or click **Radar** on
  the quick bar. The mini radar appears as soon as Aion 2 is the active window.

**Switching it off:** the switch in the kit window, **Radar** on the quick bar, or ⚙ in the mini radar →
"Switch the radar off".

## 2. Reading the mini radar

```
┌ CUBE RADAR   ● pos. 2 s   120 m ⚙ ┐   Header: age of your position, zoom, settings
│                N                  │   North is up
│          ·  ·  ·  ·  ·            │
│       ·     60 m        ·         │   Rings with their distance in metres
│      ·        ▲ 86 m ▲38   ·      │   Cube: 86 m away, 38 m above you
│      ·         ●            ·     │   ● = you, thin line = your recent trail
│       ·                   ·    »  │   » = cube beyond the zoom, in this direction
│          ·  ·  ·  ·  ·            │
└───────────────────────────────────┘
```

**You:** The blue dot in the middle is you. The thin blue line is your recent trail. It shows where you came from,
because the game does not send the direction you are facing. The dashed circle is the view range of about 100 m: the
server only sends cubes within this radius at all.

**Cubes:**

- Symbol by height: **▲** = above you, **▼** = below you, **■** = about your height (± 3 m).
- Label: `86 m ▲38` means 86 m away and 38 m above you; `≈` stands for the same height.
- Colour by state:
  - **green, filled:** visible right now
  - **orange, hollow:** out of view, probably still there
  - **yellow:** being opened
- Opened or vanished cubes disappear from the radar.
- Every new cube plays a beep.
- If you cannot reach a cube, hide it (see [Hiding cubes](#hiding-cubes)). Cubes that were neither opened nor
  reported again for 10 minutes disappear by themselves.

**Your own position (header, with a coloured dot):** The game does not send your own position all the time, only on
events, for example when you cast a buff or get attacked.

- `pos. 2 s`, **green** dot: fresh (up to 5 s)
- `pos. 20 s`, **orange** dot: a bit older (up to 30 s)
- `pos. 90 s`, **red** dot: stale; distances can be well off
- `± 40 m`: the position is only estimated; the dotted circle around you shows the uncertainty.
- `pos. ?` or "own position unknown": **cast a buff on yourself once**, then it is there.

### Arrow above the character

Instead of (or as well as) the mini radar, a **green arrow above your character** can show where to go. Switch it
under **⚙ → Overlay → Display** (Mini radar / Arrow above the character / Radar and arrow) or in the kit window on the
radar card **⋯ → Display**.

- The arrow lies flat in the landscape like a signpost: **if it points up (into the screen), the cube is ahead of
  you**; pointing right means to your right, pointing down means behind you.
- Below it are distance and height (`86 m ▲38` = 38 m above you). Under 4 m a pulsing ring shows that you are at the
  cube.
- It points to the nearest visible cube (or one being opened); if there is none, to the nearest cube that is out of
  view. Without a cube there is no arrow.
- Colours as in the radar: **green** visible, **orange** out of view, **yellow** being opened. Pale with an orange
  note about your position (its age, or "position estimated (± 40 m)") means: your own position is old or estimated;
  a buff on yourself helps.
- **How does it know which way you are facing?** The game does not send it. The radar reads it from the bright
  **view cone on the minimap** at the top right, about 12 times a second, only the pixels of that spot (like a
  screenshot). If the minimap is covered or hidden (menu, loading screen, big map), a grey circle with "?" and
  "minimap not recognised" appears instead of the arrow.
- **Moving it:** While the settings are open, the arrow shows a dashed frame and can be dragged to the right place
  with the mouse (default: above the head, middle of the screen). Without a cube it shows an example ("example · drag
  to move"). Otherwise mouse clicks go through it.
- **Minimap somewhere else?** If you changed the UI size in Aion 2, press ⚙ → "Find minimap" while the minimap is
  visible in the game. The line above the buttons shows live whether the view cone is recognised.

## 3. Using it

### Hiding cubes

Some cubes cannot be collected, for example because they are out of reach. There are two ways to stop the radar and
the arrow from pointing at them:

- **By hand:**
  - `Ctrl+Shift+Del` hides the cube the arrow points to, that is the nearest one. The arrow then jumps to the next
    cube. This also works when only the mini radar is on.
  - Or **click the cube** in the mini radar. In the game, hold `Alt` for this so the mouse pointer appears. Over a
    cube the pointer turns into a hand.

  A hidden cube stays away as long as it exists, even if it goes out of view and comes back. It does not beep again
  either. To bring hidden cubes back: in the kit window on the radar card ⋯ → "Show hidden cubes again", or ⚙ →
  "Show hidden cubes again".
- **Automatically:** A cube that was neither opened nor reported again for 10 minutes disappears by itself. Set this
  under ⚙ → "Hiding cubes" → "Hide automatically" (never, after 5, 10, 20 or 30 min). The time starts again as soon
  as there is news, for example when the cube goes out of view or someone starts to open it. If it comes back into
  view later, it appears again and beeps, because then it is obviously still there.
  - Why 10 minutes: in 164 evaluated cases every cube was opened at most 5 minutes after it was first seen, by you or
    by others.

### Enemy display (test version)

- **Red diamonds** are assigned players of the enemy faction. Below the radar ("ENEMIES") are the nearest three
  contacts with name, faction and PvP/Abyss rank.
- Each diamond holds the soldier class **1–9**, **T** for Trainee or **?** for an unknown class. This is the class,
  not the protocol code: code 14, for example, shows as **5**. Name and distance are next to it, the full rank is
  still in the list. If space is short, the name label can be left out; the digit stays in the symbol.
- Under **⚙ → Enemies → Own faction** choose Elyos or Asmodian. "Automatic (own character)" only works after an info
  packet for your own character; if the radar starts in the middle of a session it can be missing. Unknown factions
  are not shown as enemies.
- Observed are **19 = Trainee**, **17 = Eighth-Class Soldier**, **16 = Seventh-Class Soldier**,
  **15 = Sixth-Class Soldier** and **14 = Fifth-Class Soldier**. The rest of the assumed order,
  18 = Ninth-Class Soldier … 10 = First-Class Soldier (lower codes = higher rank), is marked with **`*`**.
  Other packet variants can still show "rank unknown".
- **`~` before the distance:** your own or the enemy's position is old or estimated; the direction can be off too.
  A buff on yourself can give a fresher position. Enemy positions older than 10 s disappear as a live dot.
- In ⚙ you can switch off the extra enemy display ("Show enemies with faction and PvP rank"); the cube radar stays.

### Hotkeys and visibility

- **Moving it:** `Ctrl+Shift+F11` opens the settings. While they are open, the radar stays visible and can be dragged
  with the mouse. The position is saved. `Ctrl+Shift+F11` again closes the settings.
- **Zoom:** `Ctrl+Shift+F12`, or the mouse wheel over the radar (up = closer) while the settings are open. Steps:
  60 / 120 / 250 m.
- **Overlay on/off:** `Ctrl+Shift+F10`.
- **Hide cube:** `Ctrl+Shift+Del` (the nearest cube, see [Hiding cubes](#hiding-cubes)).
- **Hiding automatically:** The radar is only visible when Aion 2 is the active window. In menus (while the mouse
  pointer is visible) it hides as well, even when the pointer is where the radar is. That way it never covers a menu.
  If you hold `Alt` (Aion 2 then shows the pointer), it stays visible until you let go. Both can be switched off in
  the settings.
- **Why admin rights?** Aion 2 runs with admin rights, and while it is in front, Windows hides the keyboard from
  programs without them. Only with admin rights does the radar see that `Alt` is held, so it does not mistake the
  pointer for a menu. If "Start with admin rights so Alt is recognised" is on in the settings, the kit therefore
  restarts itself with admin rights, and Windows asks. If you say no, the radar still runs, but `Alt` then hides it
  like a menu.
- The radar always stays on top, but never takes the focus from the game.

**Menu of the radar** (in the kit window **⋯** on the radar card, in the kit's tray menu under "Cube radar", or
right-click **Radar** on the quick bar): Settings …, Overlay on/off, Display (Mini radar / Arrow above the character /
Radar and arrow), Change zoom, Hide nearest cube, Show hidden cubes again, Open recordings folder. The card itself has
the buttons Settings, Overlay on/off and Hide nearest cube.

## 4. Settings

Open them with `Ctrl+Shift+F11` (also in the game), with "Settings" on the radar card in the kit window, or with ⚙ at
the top right of the mini radar. Changes take effect at once and are saved. While the window is open, the mini radar
stays visible so you can move and zoom it.

- **Sound for a new cube:** "Play a sound" on/off, "Test", "Sound" (Soft chime, Marimba, Water drop, Plucked
  string or the old Classic beep; you hear it when you pick it), "Volume" (you hear the sound when you change it) and
  optionally your own `.wav` file instead ("Browse …", "Use the built-in sound"). In the Windows volume mixer the
  sound is listed under the Daeva Kit.
- **Hiding cubes:** "Hide automatically", after how many minutes without news a cube disappears by itself (never, 5,
  10, 20, 30 min; default 10), and "Show hidden cubes again" (see [Hiding cubes](#hiding-cubes)).
- **Enemies:** "Show enemies with faction and PvP rank" on/off, "Own faction" (Automatic (own character) / Elyos /
  Asmodian).
- **Overlay:** "Display" (Mini radar, Arrow above the character, or Radar and arrow), "Zoom (also mouse wheel)",
  "Size" (75–150 %), "Radar opacity" and, separately, "Name list opacity" for the enemy list below it.
  - **North:** If a cube shows in a different direction than on the in-game minimap (mirrored or turned by 90°),
    change it here until it matches. The default is "−Y".
- **Arrow above the character:** "Size" (75–200 %), "Arrow opacity", a live line on the view direction reading,
  "Find minimap", "Default position" and "Reset arrow position" (see [Arrow](#arrow-above-the-character)).
- **When is the overlay visible?** "Only while Aion 2 is in the foreground", "Hide in menus (while the mouse pointer
  is visible)" and "Start with admin rights so Alt is recognised" (takes effect at the next start of the kit).
- **Other:** "Reset position" (if the radar ended up off the screen), "Open recordings folder", "Delete recordings"
  after 3/7/14/30 days or never (default 7, see [Data](#7-data)). At the bottom: "Switch the radar off" and "Close".

## 5. Where does it work?

The Hidden Cube is confirmed in **Verteron**. In other areas, e.g. **Altgard**, the cube ID is not yet confirmed with
our own data. The radar learns it as soon as a cube is opened with a key near you there.

## 6. Troubleshooting

- **The radar does not appear:** Is Aion 2 the active window? Does the game run in windowed or borderless fullscreen
  mode? Switched off by accident with `Ctrl+Shift+F10`? If needed, settings → "Reset position".
- **"waiting for data …" does not go away:** Are you in the game world? Is Npcap installed? If "Restrict Npcap
  driver's access to Administrators only" was ticked when you installed Npcap, right-click `DaevaKit.exe` and choose
  "Run as administrator".
- **`pos. ?` or "own position unknown":** cast a buff on yourself.
- **Wrong direction:** settings → change "North".
- **The arrow shows "?" / "minimap not recognised":** Is the minimap visible at the top right and not covered by the
  radar overlay? With a different UI size, ⚙ → "Find minimap". If the arrow is always off by 90° or 180°, check
  "North": radar and arrow must match the minimap.
- **No sound:** Is "Play a sound" on in the settings? Press "Test". Check the Daeva Kit in the Windows volume mixer.
- **No more cubes after a game patch:** The game has probably changed its packet numbers. The radar card in the kit
  window then shows a note with ⚠. Please wait for a new version of the kit.

## 7. Data

- Everything the radar stores is in `%LOCALAPPDATA%\CubeRadar` (type it into the Explorer address bar, or use the kit
  window → "Folders ▾" → "Cube radar (recordings, sightings)"): recordings, cube database, settings, log.
- The recordings contain your captured game traffic, **including character names and chat**. Do not upload them
  anywhere public, not even to a GitHub issue.
- A recording takes about 100–700 MB per evening. That is why the radar deletes sessions older than **7 days** by
  itself, at start and every 6 hours after that. Set this under ⚙ → "Other" → "Delete recordings" (3, 7, 14, 30 days
  or never). The cube database and the settings stay. If you want to keep a recording, copy its folder somewhere
  else.
- **Removing the radar data:** switch the radar off and delete the folder `%LOCALAPPDATA%\CubeRadar`.

## Markers (optional)

If you want to help improve the radar, record with `DaevaKit radar dump live` (in a console, see
[TECHNICAL.md](TECHNICAL.md#recording)) and set markers while doing so. They only end up locally in the recording:

- `Ctrl+Shift+F5`: cube seen in the game
- `Ctrl+Shift+F6`: cube opened
- `Ctrl+Shift+F7`: cube out of view
- `Ctrl+Shift+F8`: cube back in view
- `Ctrl+Shift+F9`: note

Switch the radar module in the kit off first, otherwise both read the same traffic twice.
