# Errors Daeva Kit

One program for the Aion 2 tools of the guild **Error**. It bundles a DPS meter, a raid announcer, a cube radar, a
character tracker, a party list, damage numbers, buff alerts, skill cooldowns and a ping display. You switch every module on and off on its own; all of them read the game traffic through **one** shared
capture.

![The kit window](docs/kit.png)

![The quick bar at the top of the screen](docs/quickbar.png)

| Module | What it does |
|---|---|
| **DPS meter** | Damage, healing, buffs, debuffs and deaths of every player, boss HP with the time to kill, skill and rotation details, after a kill every player's rank among all players worldwide of the class and CP (NotMeter), history with personal bests and a raid analysis pull by pull (timeline, deaths, mechanics) with strengths and weaknesses ([details](docs/meter/README.md)) |
| **Raid announcer** | Calls out boss attacks with voice and countdown bars (Ludra, Ketu, Rahu, dungeon bosses) and records raids for the analysis ([details](docs/ansager/README.md), [mods](docs/ansager/MODS.md)) |
| **Cube radar** | Hidden cubes nearby on a mini radar with an arrow to the nearest one, plus enemy players with faction and PvP rank ([guide](docs/radar/GUIDE.md), [technical notes](docs/radar/TECHNICAL.md)) |
| **Character tracker** | Your characters as cards, like in the Shugo app: Odyle energy, tickets and entries straight from the game, what is about to go to waste, what is left to do today and this week. The card of the character you play sits on top of the game (see below). Keeps track in the background, also while switched off |
| **Party list** | Your party on top of the game: class, name, HP and mana of everyone, who is dead and for how long, who is not in your instance; in a raid also the other group of the force (see below) |
| **Damage numbers** | Your hits as numbers popping up over the game, clearer than the game's own: one number per skill with its icon, your biggest hits with a flash, heals and damage taken beside them (see below) |
| **Buff alerts** | Your own buffs and stacks with the time left – Bloodlust for Assassins, Judgment for Templars, or any own buff you pick – and a short sound just before one runs out. It only shows and warns, you press the skills yourself (see below) |
| **Skill cooldowns** | An icon for every skill you pick, each placed where you like: the time until it is back and the uses left (Ambush 3), exactly as the game sends them, and a short sound when it is ready again if you like (see below) |
| **Ping** | A small box with your ping to the game server, always on top |

At the first start the DPS meter and the raid announcer are on, the other modules are off.

### Character tracker

![The character tracker (made-up characters)](docs/checklist.png)

- **One card per character,** like in the Shugo app: class, name and CP, the time to the daily (**D**) and the weekly
  (**W**) reset, Odyle energy with its bar ("refill in 2h 53m", "full Thu 11:00"), the tickets, then **This week** and
  **Today** with their progress, notes at the end.
- **Don't miss:** what loses the next refill is red, on the card and at the top of the window: Odyle energy at 840 (15
  lost every 3 hours), Nightmare, Shugo Festival and Dimensional Invasion tickets without room for the refill of the
  daily reset (+2, +3, +1). Tickets the refill fills up are orange on the card ("full in"). The account's tickets count
  once.
- **Overlay:** the card of the character you play stays on top of the game, at the left edge, and shows only while
  Aion 2 is in front. Drag it anywhere; right-click it to open the window, put it back or hide it.
- The character you log in with is added by itself. Others you add with **+ Character**.
- **Lines:** click a checkmark or a counter to change it. Right-click a line to rename, move or delete it, or to change
  its kind: checkmark or counter (cleared daily or weekly), number, text, or **From the game**. **+ Line** adds one for
  all characters.
- **From the game:** the game sends its counters when you log in and when you enter an instance, then every change.
  Known: Odyle energy (with the crafted bonus in blue, e.g. `535 (+2,000)/840`), Nightmare tickets, Shugo Festival and
  Dimensional Invasion tickets (shared by all characters of the account) and Ascension trial entries (done when none is
  left). `≈` means grown since the game last sent it (Odyle energy +15 every 3 hours, Nightmare tickets +2 a day).
- **Today and this week from the game:** Kinah gained today (of the 1M cap) and the Abyss points with their cap as bars;
  **Today:** Duty Missions (of 5), Kinah cap, Supply: emergency; **This week:** Abyss time left (with the bonus time),
  Supply: weekly. They come with the log-in and with every change; the daily reset and a new supply board start them
  at 0. Your own lines follow.
- **In the background:** the tracker keeps the values of every character you play while the kit runs, also when the
  module is switched off, so the cards are complete when you open them. A kit started in the middle of the game gets
  only the changes; the card then says "Some values as of …" until you change character once (or enter an instance),
  which brings the whole list again.
- **Pets:** the game sends a character's pet collection when it logs in, and every change while you play (souls
  gained, a pet reaching a level). **Pets** (at the top of the window, or in the module's menu) lists every pet with its
  genus, its level, the souls gathered and the souls still missing for the next level (25 for level 2, then 75 more for
  level 3, the highest; what is left over counts on). The pet out at the log-in is gold, pets at the highest level are
  grey. **Only pets that can still level up** leaves those out, **Also pets you don't have yet** adds the missing ones.
  Click a column to sort, e.g. by souls still needed. The game sends numbers, not names: the kit has a table of the
  names and genera. `%APPDATA%\DaevaKit\pets.json`
  (`{ "pets": { "1002": { "name": "…", "genus": "…", "from": "…" } } }`) adds or corrects names without a new kit.
- **Black Cloud Merchant:** open the shop in the game and a small list comes up at the top right: the pets for sale
  (Special and Pets tabs) that can still level up, with your souls (`20/25 souls`), pets you don't have yet first, then
  the ones closest to their next level; sold out (or just bought) dimmed at the end. It goes when you close the shop.
  Drag it anywhere; right-click hides it until the next shop. It comes also while the character tracker is switched
  off; on and off in the module's menu (**···**).
- **Other dungeons:** run the dungeon, then right-click a line → **From the game**. The counters that changed last are
  at the top (e.g. `1 → 0, 3 min ago`); pick the one that matches.
- Resets: daily at 07:00 UTC, weekly on Wednesday at 07:00 UTC.

### Party list

![The party list in a raid (made-up names)](docs/party.png)

- **Everyone in your group** in the game's order, you with a gold frame: class icon, name, HP as a bar and in percent
  (green, yellow below half, red below a quarter) and mana as a thin blue line. Players from another server have its
  tag after the name (`TRI`).
- **Dead** members are red with the time since they died (`dead 0:37`), members in another zone or instance say
  `not here`. The header counts the dead.
- **Raids:** your own group on top, the other group of the force under **FORCE**. **The force in a box of its own**
  (right-click) puts the force in a second box that you place on its own, e.g. at the other edge of the screen.
- It shows only while you are in a group and Aion 2 is in front. Drag it anywhere; right-click it for its options:
  show yourself, the other group of the force, mana, HP as numbers (`32.3k`) instead of percent, only in dungeons and
  raids, lock in place (click-through).
- Everything comes from the game: the party list it sends when you join a party or enter an instance, and the HP of
  the members it sends while you play. The kit reads them the whole time, also while the module is off, so the list is
  complete when you switch it on. Started in the middle of a raid, the kit learns the members from their HP and their
  names as they come into view.

### Damage numbers

![Damage numbers (the test of the kit window)](docs/damage-numbers.gif)

- Your hits pop up as numbers over the game, in the middle of the screen above your character. A new number comes in at
  the bottom with a little spring and pushes the older ones up and off to the side in an arc, so nothing overlaps; each
  fades a moment after its last hit.
- **Movement** (in its menu): **Up in an arc to the side** (the default), **Straight up**, **Up and out to both sides
  (V)**: every other number moves out to the left, the others to the right, or **Fountain**: every number thrown on an
  arc of its own, steep or flat, left and right in turn, moving out of the way of the others.
- **Clearer than the game's own:** the hits of one skill within a moment are one number with the skill's icon and the
  count (`45.2k ×3`); hits below a fifth of your big ones go together into one small grey number; at most five numbers
  at a time.
- **Critical hits** are gold. **Your biggest hits** (the best tenth of your last 300) come with a flash, rays and a
  shake. Damage over time is lilac, misses grey.
- **Perfect hits** get a turquoise diamond ◆, **double damage** a pink bolt ⚡ after the number; with several hits the
  count goes with it (`52.1k ×2 ◆1` = 2 hits, 1 of them perfect).
- **A skill whose hits come one by one** (like Heart Gore, 8 hits in over a second): the number counts up, and each new
  hit flies out of it as a small `+15.2k` in the colour of its kind. Hits that land all at once just add up.
- **Heals** you give are green on the right (`+3,210`), **damage you take** red on the left (`−7,960`, off at first),
  blocks and parries marked.
- It shows only while Aion 2 is in front, and clicks go through it. To move it: **Unlock to move** on its card in the
  kit window, drag the box, then **Lock in place**. **Show a test** plays a few made-up hits. Options in its menu (**⋯**
  on its card, or right-click it while unlocked): heals, damage taken, ticks, short numbers (`12.4k`), skill icons,
  size.
- **Colours …** (in the same menu): your own colour for every kind (normal, critical, the flash of the biggest hits,
  perfect, double, damage over time, small hits, heals, damage taken): click a swatch for the colour picker or type
  the hex value (`#FF9624`), with a live preview; **Default** puts one back, another button all of them.
- It takes the hits from the DPS meter's reading of the game, so it works with the meter window on or off.

### Buff alerts

![Buff alerts: an Assassin in a raid, a Templar, a Ranger about to lose Arrow Scattershot, a Chanter, a class with nothing picked](docs/buff-alerts.png)

Until 1.0.35 this was the Assassin's **Ambush helper**. Now every class can pick the buffs and stacks it keeps up.

- **The box:** one line per buff: its stacks as diamonds, a bar with the time left (green, yellow, then red) and the
  seconds. The thin line in the bar is where the sound comes.
- **Picked from the start** (found in season 2): Assassin **Bloodlust** (3 stacks, 7 s), Gladiator **Furor** (2 stacks,
  10 s), Templar **Judgment** (4 stacks, 3 s), Ranger **Arrow Scattershot** (10 stacks, 5 s), Chanter **Spinning
  Strike** (3 stacks, 30 s), Cleric **Radiant Benediction** (10 s). The other classes start with nothing picked.
- **Buffs to watch …** (in its menu, or on its card) lists, per class, every buff of your own the kit has seen in a
  fight, with its stacks, how long it lasts and how often you had it. Tick the ones you want in the box, and per buff
  whether it sounds and how early (0.5 to 5 s). **Back to the suggestions** undoes your list for that class. The list
  is kept in `%APPDATA%\DaevaKit\buffs-seen.json` and grows while you play, also with the box switched off.
- **The sound:** a short rising double note shortly before a stack runs out, once per run-out. **Sound** in the menu
  picks how it sounds (Marimba at first; Soft chime, Water drop, Plucked string, or the old Classic beep);
  `DaevaKit sounds <folder>` writes all built-in sounds as .wav files to listen to. **Volume** in the menu.
- Insignia (Assassin) is in the list, but not picked: they stack so fast that few need to watch them. Their uptime is
  in the DPS meter (your row → **Buffs received**).
- The kit only reads what the game sends about your own character. **It never presses a key.** Cooldowns and uses of
  your skills are a module of their own: **Skill cooldowns** (below).
- It shows only while Aion 2 is in front, and with **Only in fights (and 30 s after)** (on at first) only while you use
  skills. Drag it with the mouse; **Locked in place (click-through)**, **Reset position** and **Show a test** (nine
  seconds of made-up stacks, with the sound) in its menu (**⋯** on its card, or right-click it).

![Buffs to watch: an Assassin's own buffs seen in a raid](docs/buff-alerts-window.png)

### Skill cooldowns

![Skill cooldowns: Ambush with one of three uses ready, Shadowstrike, Triniel's Dagger, Illusive Clone, Heart Gore with four of five, Evasion Stance ready](docs/cooldowns.png)

- **One icon per skill**, each a small window of its own: drag it anywhere while the icons are unlocked (dashed frame),
  then **Locked in place (click-through)** in its menu (right-click an icon). **Put the icons back in a row** brings them
  back to the middle of the screen; the overlay layouts (Ctrl+Alt+F1–F3) keep their places too.
- **What it shows:** a dark sweep for the time left with the seconds in the middle, and for skills with several uses
  ("consecutive uses": Ambush 3, Heart Gore 5) the uses ready in the corner (red at 0). A short glow when a use is back.
- **Exact times:** the game sends the cooldown with every cast of your own, already with your cooldown reduction (and
  the shorter one while a buff cuts cooldowns). It also says when a hit takes time off, a skill resets another one or a
  use comes back. The icons count down between those messages, nothing else is guessed.
- **Skills to track …** (in its menu, or on its card) lists every active skill of a class; the ones you used come first,
  with their uses and cooldown. Tick the skills you want an icon for, and **Sound** for the ones that should sound when
  they are ready again. What the kit saw is kept per character in `%APPDATA%\DaevaKit\cooldowns-seen.json`, also while
  the icons are switched off.
- **Ready sound:** a short note when the last use of a ticked skill comes back. **Ready sound** in the menu picks how it
  sounds (the kit's sound styles), how loud and how early (when the skill is back, or 0.5, 1 or 2 s before).
- **Icon size** (Small to Huge), **Only in fights (and 30 s after)** (on at first), **Hide an icon while its skill is
  ready** and **Show a test** (twelve seconds of made-up cooldowns, to place the icons without the game) in its menu.
- Until you use a skill after the kit started, its icon shows it ready, with the uses seen before.
- It only reads what the game sends about your own character. **It never presses a key.**

![Skills to track: an Assassin's skills after a raid](docs/cooldowns-window.png)

## Install

1. Install **Npcap**: <https://npcap.com/#download>, with the default options. The kit uses it to read the network
   traffic of Aion 2, read-only (like Wireshark).
2. Download `DaevaKit.exe` from the [latest release](https://github.com/dr89mh/errors-daeva-kit/releases/latest) and
   put it in a folder of its own, e.g. `C:\Games\DaevaKit\`. Not under "Program Files": the kit could not update
   itself there.
3. Start it. Windows SmartScreen warns the first time ("Unknown publisher"): **More info → Run anyway**.

## Using the kit

- **Kit window:** one card per module with an on/off switch, buttons for the most common actions and a **⋯** menu with
  all of the module's settings. The settings are there also while a module is off: what you change is saved and used
  when you switch it on. At the bottom: **Quick bar ▾**, **Overlays ▾**, **Start with Windows**, **Show this window at start**,
  **Automatic updates**, **Check for updates**, **Folders ▾** and **Exit the kit**.
- **Quick bar:** a slim, see-through bar at the top of the screen.
  - Click a module to switch it on or off. Modules that are on are lit and underlined in red.
  - Right-click a module for its menu (with its settings, also while it is off).
  - The red X opens the kit window.
  - Drag the bar to move it.
  - The ping is not in the bar: switch on the **Ping** module for its own small box.
  - By default it only shows while Aion 2 (or a window of the kit) is in front. **Quick bar ▾** switches it to
    "Always show" or "Hide the quick bar", and puts it back at the top of the screen.
  - **Quick bar ▾ → Icons only:** a smaller bar with the module icons and without their names; the name shows while
    the mouse is on an icon.
  - **Quick bar ▾ → Upright:** the bar stands upright, the modules one below the other, for a screen edge (it starts at
    the middle of the left edge; drag it anywhere). Works with and without the names.
- **Notification area** (red X, bottom right):
  - A left click opens the kit window.
  - A right click opens the menu with every module and its settings (also of the modules that are off).

Closing the window does not end the kit; use **Exit the kit** or **Exit** in the tray menu.

### Overlays

What all overlays share (meter, announcer, radar, ping, quick bar, character card, party list, damage numbers, buff
alerts), under **Overlays ▾** in the kit
window and in the tray menu:

- **Snap to the screen edges and to each other** (on): while you drag an overlay, it snaps to the screen's edges and to
  the edges of the other overlays, side by side or lined up.
- **Hide while a game menu is open** (off): AION 2 shows the mouse pointer only for a menu (inventory, map …) or while
  Alt is held. With this on, the overlays hide while a menu is open and come back when it closes; with Alt held they
  stay, so you can click them. The cube radar has its own option for this (on by default). Without admin rights
  Windows hides the Alt key from the kit while the game is in front; then Alt counts as a menu too.
- **Layouts Raid, Farm and Stream:** place the overlays, then **Save the overlays' places as "Raid"**. **Use it now**
  or **Ctrl+Alt+F1** (Raid), **F2** (Farm), **F3** (Stream) puts them back; the meter gets its size back as well.
- **Reset all positions** (**Ctrl+Alt+Home**): every overlay back to its first place on the main screen, for one that
  got lost on a screen that is gone.

Each overlay has its own options as well:

- **DPS meter → Show only during fights (and 30 s after):** Ctrl+Alt+D shows it for 30 s in between.
- **Character tracker → Overlay only outside dungeons and raids.**
- **Party list → Only in dungeons and raids.**

## Moving over from the single programs

The kit replaces `DpsMeter.exe`, `RaidAnsager.exe` and `Cube Radar.exe`.

- **Settings, fight logs, history, mods and radar sightings are kept.** The kit uses the same folders as the old
  programs (see below) and gives the old German file names English ones at the first start.
- If old programs still run when the kit starts, the kit offers to close them. They would read the same traffic and
  take the same hotkeys.
- If you started the old programs with Windows: switch their autostart off and tick **Start with Windows** in the kit.
  Then the old exe files can go.

## Hotkeys

| Keys | Module | Action |
|---|---|---|
| Ctrl+Alt+D | DPS meter | show / hide the meter |
| Ctrl+Alt+N | DPS meter | new fight |
| Ctrl+Alt+L | DPS meter | click-through on / off (clicks go through the meter to the game) |
| Ctrl+Alt+O | Raid announcer | move the overlay (drag it, then Ctrl+Alt+O again) |
| Ctrl+Alt+M | Raid announcer | mute on/off |
| Ctrl+Alt+T | Raid announcer | test callout |
| Ctrl+Alt+K | Raid announcer | mark the last boss attack as important |
| Ctrl+Shift+F10 | Cube radar | overlay on/off |
| Ctrl+Shift+F11 | Cube radar | settings |
| Ctrl+Shift+F12 | Cube radar | change zoom |
| Ctrl+Shift+Del | Cube radar | hide the nearest cube |
| Ctrl+Alt+F1 / F2 / F3 | Kit | put the overlays where the Raid / Farm / Stream layout has them |
| Ctrl+Alt+Home | Kit | reset all overlay positions |

The hotkeys of a module only work while it is on; the kit's own always.

## Admin rights

The kit needs no admin rights. The only exception is the radar with both settings **Hide in menus (while the mouse
pointer is visible)** and **Start with admin rights so Alt is recognised**. Aion 2 runs as administrator, so only a
program with admin rights can see that you hold Alt in the game. With both on, the kit restarts itself with admin
rights (Windows asks).

## Updates

The kit looks for a new version at the start and every 6 hours. It installs it only when no fight is running and you
are not in a dungeon or raid, then restarts. Switch this off with **Automatic updates** in the kit window; **Check for
updates** does it by hand. Both are also in the tray menu and in the quick bar's menu (right-click the logo); when an
update is found, the button reads **Install update x.y.z now**.

A game patch often only moves the game's packet ids. All modules read them from **one** packet table
(`src/Meter/opcodes.json`), and the kit fetches a newer table from this repository by itself (with automatic updates
on), so such a patch needs no new kit version.

## Where the data is

| Folder | Content |
|---|---|
| `%APPDATA%\DaevaKit` | the kit's settings (which modules are on, window and bar positions), the character tracker (`characters.json`), `errors.log` |
| `%APPDATA%\DpsMeter` | DPS meter: settings, history, personal bests, learned names, `errors.log` |
| `%APPDATA%\RaidAnsager` | raid announcer: fight logs, captures, own mods, `errors.log` |
| `%LOCALAPPDATA%\CubeRadar` | cube radar: settings, sightings (`radar.db`), recordings (deleted after the set number of days) |

**Folders ▾** in the kit window opens each of them.

## Internet

The kit only reads and sends nothing to the game. It goes online only:

- for updates (GitHub), which you can switch off;
- after a boss kill, for the worldwide rank in the DPS meter: NotMeter's public DPS boards (GitHub, repository
  `Not4You-Dev/NotMeter-Global-Ranking-Cache`), only downloads, nothing is sent; switch it off in the meter's menu;
- when you share something with the guild's admin yourself, through the guild's small upload service (a Cloudflare
  Worker, [`server/upload-worker`](server/upload-worker)). Nothing goes out without your click, never player names:
  - **Upload logs for the timers** (raid announcer, see its [README](docs/ansager/README.md)): fight logs;
  - **Share my results with the guild** (DPS meter → DPS test on a dummy): length, class, CP and DPS of your tests;
  - **Report a problem** (kit window or tray menu): what you write, the kit and Windows versions, which modules are
    on, the capture state and the error logs. Your Windows user name and PC name are removed. You get a code to tell
    the admin.

The admin collects all of it with `DaevaKit ansager collect` and sees the shares with `DaevaKit shared`.

## Problems

- **"Aion 2 is not running" / "waiting for the game connection"** in the window's header: the game is not connected
  to the game server yet. **"no network adapter carries the game connection (VPN?)"** usually means that a VPN routes
  the game. Switch the VPN off for Aion 2.
- **"packets unknown: game patch? waiting for a new packet table"** in the header (red dot): the game talks, but the
  kit knows hardly any of its packets, so meter, announcer, radar and tracker see nothing. A game patch moved the packet
  ids. The kit loads the fixed table by itself as soon as it is on GitHub (with automatic updates on, at the start and
  every 6 hours); restarting the kit fetches it at once.
- **A module does not start:** the kit shows a message and writes the error to `%APPDATA%\DaevaKit\errors.log`.
- **Anything else that goes wrong:** **Report a problem** in the kit window (or the tray menu) sends a short note and
  the error logs to the guild's admin. Tell the admin the code you get.
- **No sound from the announcer:** muted (Ctrl+Alt+M)? Test with Ctrl+Alt+T. Windows needs an English voice
  (Settings → Time & language → Speech → Add voices).

## For developers

```
DaevaKit                                  start (window, quick bar and icon in the notification area)
DaevaKit replay <file.pcapng> [--speed 4] [--from S] [--only meter,ansager,radar,ping,chars,party,combat,cooldowns]
                                          play a recording in the switched-on modules
DaevaKit party-preview <file.pcapng> <out.png> [--at S] [--every S] [--numbers] [--apart] [--anon]
                                          the party list S seconds into a recording, as text and picture
DaevaKit combat-preview <file.pcapng> <folder> [--from S] [--seconds N] [--fps 30] [--taken] [--demo]
                       [--motion arc|stack|spread|fountain]
                                          your damage numbers of a moment of a recording as PNG frames
DaevaKit combat-colors-preview <out.png> [key=#hex …]
                                          the colour window as a picture (nothing is saved)
DaevaKit meter …                          commands of the DPS meter (report, analysis, preview …)
DaevaKit ansager …                        commands of the raid announcer (analyze, preview, check …)
DaevaKit radar …                          commands of the cube radar (dump, census, devices …)
```

Building: .NET 10 SDK, `dotnet build DaevaKit.slnx`; tests with `dotnet test tests/CubeRadar.Tests` and
`python -m unittest discover -s tests`. `publish.cmd` builds `dist\DaevaKit.exe` as one file.

| Folder | Content |
|---|---|
| `src/App` | the kit: one capture for all modules, window, quick bar, tray, updates, ping module |
| `src/Kit` | the interface between the kit and its modules (`IKitModule`, `IKitHost`) |
| `src/Core` | capture, TCP and frame decoding, radar engine (shared core) |
| `src/Meter`, `src/Ansager`, `src/Radar` | the three big modules |
| `tests`, `fixtures` | tests of the core and the radar |
| `tools` | helper scripts (game data, icons, logo, radar analyses) |
| `server/upload-worker` | upload service of the raid announcer (Cloudflare Worker) |

A module gets every packet of the shared capture (`OnPacket`) and builds its own view from it. Switching on and off
works at run time; a module that is off holds nothing open (no windows, hotkeys or files).

The radar's research log of the game protocol is in [docs/radar/FINDINGS.md](docs/radar/FINDINGS.md).

License: GPL-3.0, see [LICENSE](LICENSE). Parts are derived from
[cyberbadger6969/aion2-dps-meter](https://github.com/cyberbadger6969/aion2-dps-meter); derived files say so in their
header.
