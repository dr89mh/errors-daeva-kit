# DPS meter

A module of the [Errors Daeva Kit](../../README.md).

A damage meter overlay for Aion 2, in the style of NotMeter and A2Tools: damage, **buffs**, **debuffs**, healing and
damage taken per player, the **boss HP with an estimated time to kill**, and a click on a player opens their **skill,
rotation, buff, debuff and death details**. After the raid, the **raid analysis** goes through every pull second by second
(boss HP, who died to what, the mechanics) and then sums up every member's strengths and weaknesses. It only
reads the network traffic of Aion 2 (Npcap, like Wireshark) and changes nothing in the game. It goes online only to
fetch the new packet table from GitHub after a game patch (off when the kit's automatic updates are off), to load
the skill icons from NCSOFT's official game data server (can be switched off) and to fetch NotMeter's DPS boards for
the worldwide rank after kills (can be switched off, see below).

![Meter overlay](meter.png) ![Buffs tab of the meter](meter-buffs.png) ![Debuffs tab of the meter](meter-debuffs.png)
![Meter after a kill: every player's rank among all players worldwide](meter-worldwide.png)

![Skill details of a player](details.png)

![Buffs and debuffs a player gave](details-buffs.png)

![A player's debuffs on the boss](details-debuffs.png)

![Rotation of a player](details-rotation.png)

![The last seconds before a death](details-deaths.png)

![Raid analysis: one pull second by second](analysis-pulls.png)

![Raid analysis: strengths and weaknesses of every member](analysis.png)

![Raid analysis after a kill: every member against all players worldwide](analysis-worldwide.png)

![Raid analysis: every member's deaths by cause, whose fault and pull](analysis-deaths.png)

![Raid analysis: progress and DPS per pull](analysis-group.png)

*Player names in the images are made up.*

- **Meter:** a row per player with the class icon of the game and one colour per class, with DPS, total, share and
  deaths. The class comes from the player's record in the game, so buffs and effects of other classes (a Gladiator's
  Predation, a Chanter's Protection Circle) do not change the colour; a player whose record the meter missed gets the
  class whose skills they use most. In front of the numbers each player's combat power (CP, e.g. 227.5k) in a small box, as soon as the game
  has sent it: for other players when they come into view, for you at the login or zone change. The kit keeps it even
  while the meter is off, so a meter switched on later has it too; names and CP are also kept for 6 hours across
  restarts (switch the box off in the menu: **Combat power (CP) after the names**). After each name the player's server
  as in the game, dimmed, e.g. `[PHE]` (menu: **Server after the names**; the detail window shows the full name). Your own row has a gold edge and a bold name. Tabs for damage, buffs,
  debuffs, healing and damage taken. A click on the fight title picks the fight: the current one, all fights together, or an earlier one (finished boss fights are
  marked ✔ killed or ✖ with the HP left).
- **DPS test on a dummy:** menu → **DPS test on a dummy** → 60 or 120 seconds. The test starts with your first hit,
  counts only your own damage (with your summons) and runs exactly that long, pauses included. A bar under the title
  shows the time left, then the result with your best for the class and length (**new PB ★** when you beat it). The
  result stays on screen until you pick another fight; **Cancel the test** stops it. Every finished test is noted in
  `%APPDATA%\DpsMeter\tests.jsonl` (time, length, class, CP, DPS; no names). **Share my results with the guild** sends
  the new ones to the guild's admin, who sees what each class does at its CP (`DaevaKit shared`).
- **Boss bar:** the boss HP in % and as numbers, and **"kill in ≈ 2:02"**: the HP left divided by the party's damage on
  the boss over the last two minutes. On 15 recorded boss kills about half of the estimates were within ±25 % of the
  real time; it gets better the steadier the fight. Once you have killed the boss, the bar also shows your best kill
  time ("PB"). Menu → *Boss bar (HP and time to kill)* switches it off (the HP is then in the header).
  *Time to kill from the DPS of* picks the damage the estimate uses: the last 5 s, 30 s, 2 min (the default, the
  steadiest) or the whole fight.
- **Worldwide rank (NotMeter):** after a boss kill a small coloured box in front of every player's DPS: better than so
  many percent of all players worldwide of the same class with the same combat power (CP in steps of 25k) on that
  boss. The numbers come from [NotMeter](https://notmeter.com/), with the permission of its author: for every boss,
  class and CP band the best kill of each player outside Korea and Taiwan (Europe, America, Asia), often hundreds or
  thousands of players. The colours are the ones known from log sites: grey below 25, green, blue from 50, purple from
  75, orange from 95, pink from 99. The detail window says it in words ("worldwide 60 % (225–250k CP, median
  59.2k/s)"). Only kills count, not wipes; the DPS is the damage over the whole fight, as NotMeter counts it. As
  NotMeter keeps every player's *best* kill, an ordinary kill lands a little lower than it would among all kills.
  Bosses with data: Ludra normal and hard (with Rahu and Ketu), the hard modes of Fire Temple, Krao, Draupnir, Bakron,
  Urugugu and Ferocious Horn, Deus 4, Arkanis 4 and Nightmare Zikel 10. No box without the player's CP or with fewer
  than 20 players in the band. The kit fetches NotMeter's list of boards at most twice a day and only the boards a kill
  needs (a few KB each), and keeps them in `%APPDATA%\DpsMeter\notmeter`. Menu → *Kills: rank among all players
  worldwide (NotMeter)* switches it off; then nothing is fetched.
- **Loot share:** in a boss fight the percentage of each row is that player's damage **on the boss** against the
  boss's **max HP**: green from 5 %, red below. Loot needs 5 % of the boss's HP, and this number never drops: a player
  who died keeps it while the others finish the boss (the part of the party's damage would shrink). Damage on adds
  does not count. Menu → *Boss fights: % of the boss's max HP (loot needs 5 %)* switches back to the part of the
  party's damage.
- **Current DPS:** while a fight runs, the damage tab has a light blue column with each player's DPS of the **last 5
  seconds**, in front of the average in white (menu: *Current DPS (last 5 s, light blue)*). When the meter is narrow,
  the total column makes room for it.
- **Enrage bar:** for a boss with a known enrage timer (so far **Eternal Ludra: 10:00**, every difficulty) a second
  bar under the boss bar. The grey part is the fight time, the red marks are the enrage, the coloured part is the time
  the party still needs at its damage: green **✔ Kill ≈ 7:40** before the enrage, red **✖ Enrage first** after it.
  On the right **need 188k/s** (the boss's HP left divided by the time until the enrage) and **now 416k/s** (the
  party's damage on the boss of the last 5 s; green when it is enough, red when not). After the fight: *✔ Killed at
  6:13 · 3:46 before the enrage* or *✖ Wipe at …*. Menu: *Enrage bar (kill in time? Ludra: 10 min)*. More bosses go
  into `src/Meter/Meter/EnrageTimers.cs`.
- **Fights are found by themselves.** Every boss gets its own fight. A fight ends when all enemies are dead or nothing
  hits for a few seconds (a boss fight: 25 s, so phases without damage stay one fight).
- **Wipes end the fight at once.** When the party dies and the boss goes back to full HP, the clock stops at the last
  hit and the boss bar keeps the HP the pull got to. The next pull is a fight of its own, however quickly the party is
  back. Damage over time ticking after the reset, heals while the party gets back up and a straggler hitting the boss
  once more do not count. A boss that dies right after it went back to full HP (a scripted ending) is still a kill.
- **Always counting:** the meter reads the game the whole time the kit runs, also while it is switched off. Switched on
  in the middle of a boss fight it has the whole fight from the pull, and every fight before since the kit started
  (with the raid analysis); boss kills and personal bests go into the history either way. Switching it off only closes
  the windows; the module card then says *off · still counts the fights in the background*. Test with a replay:
  `DAEVAKIT_TEST_LATE_START=1` switches the modules on only after the recording was played.
- **Buffs:** the second tab ranks the players by the party damage dealt while their party buffs were up (in % of the
  party's damage). In the details, *Buffs* lists every buff and debuff a player gave, with kind (party, debuff),
  targets, uptime, how often it was applied and the party damage dealt while it was up; *Buffs received* lists what
  was on the player (from the party, their own, enemy debuffs) and their own damage while it was up. The Assassin's
  **Bloodlust** and **Insignia** (season 2) are there as their own buffs; a buff's end comes from the server's clock,
  so a stack refreshed again and again (whose duration the game counts from its first start) and Insignia used up by
  Insignia Explosion count only as long as they were really up.
- **Debuffs:** the third tab ranks the players by how long at least one of their debuffs (damage over time, taunts,
  weakening …) was on the boss, in % of the boss's time (from the first hit on it to its death; several bosses at once
  count together; a fight without a boss counts the enemy hit hardest). The bars show the uptime itself, a full bar is
  all the time. A click opens the details with every debuff: uptime, how often it was applied, its own damage over time
  (**DoT damage**, also as a share of the player's damage), the party damage dealt while it was up, and the uptime over
  the fight. How much *more* damage the boss took because of a debuff the game does not say (see below).
- **Skill details:** tiles (damage, DPS, share, hits, crit, back attack, perfect, double, multi hit, max hit, deaths),
  DPS over the fight (5-second average, the dashed line is the average), and a table of every skill **with its in-game
  icon** and share, DPS, hits, crit %, back %, perfect %, double %, multi hit %, average, max and misses. Click a
  column header to sort. Damage over time has its own row ("(DoT)"). ◀ ▶ steps through the players of the fight.
- **Rotation:** when the player used which skill, one lane per skill over the fight, with casts, casts per minute and
  the average gap. Good for comparing with a stronger player of the same class.
- **Deaths:** for every death the last 10 seconds before it: hits and heals with source, amount and the HP after, the
  killing blow and how often the player died to what. Known boss mechanics are named ("Tornado", "Stomp and spikes")
  and marked as avoidable.
- **Dungeon runs:** in a dungeon a bar under the header shows the run time, bosses killed (x of y), wipes and your
  best run there. Boss kills and runs are kept in a history; a new personal best shows a notification, and the boss
  bar shows the best kill time of that boss.
- **Raid analysis** (menu → *Raid analysis (pull by pull, strengths and weaknesses) …*, or *Raid analysis* on the
  meter's card in the kit window): for the current session (*This session*) or a recording (*Open recording …*, e.g.
  of the [raid announcer](../ansager/README.md); the file dialog starts in its recordings folder), per boss or all
  bosses together. First every pull on its own, then the summary of all of them:
  - *Pull by pull*, like the fight pages of log sites: a chip per pull (number, deaths, kill time or boss HP left, a
    bar of the progress; ← → or a click to switch, a click on a bar of the *Group* tab opens that pull). For the pull:
    - a **timeline** of the boss HP with the party's damage per 5 s behind it, the wipe in red, and below it every
      death (in the player's class colour, faded when it was a wipe or a group mechanic) and every boss mechanic
      that hit someone (orange: one can dodge it, yellow: the group has to solve it, blue: the tank). Hovering shows
      the moment: time, boss HP, the party's damage, how many were dead, and the marks under the mouse;
    - a **lane per player** on the same time axis: busy (a key pressed), idle, dead, ✕ the deaths, ▼ hits by
      mechanics one can dodge; on the right the DPS while alive, HPS (healers), the part of the boss's max HP (green
      from 5 %, enough for loot), active time and deaths (own ones in brackets);
    - **What happened**, line by line: the boss every 10 % (with the party's damage), the mechanics and whom they hit,
      every death with its cause, whose fault it was and what hit the player before ("before: Tornado 6,964 (9.1 s),
      Tornado 43.9k (0.0 s) · healed 13.7k in the last 5 s"), the wipe as one line, the kill or the HP left. A click
      on a death opens the full recap (every hit and heal of the last seconds with the HP after it), a click on the
      wipe lists everyone who died in it;
    - the **mechanics of the pull**: how often each came, how many died to it and who was hit how often;
    - *Copy pull for Discord* copies the pull as text.
  - *Members*: every member with DPS rank, active time, own deaths, mechanic hits, crit, back attacks and up to four
    strengths and weaknesses with a tip, e.g. "Damage 18 % below the class average → compare the rotation tab with a
    stronger player of the class", "Died 5× to Stomp and spikes → dodge or block", "Sprint Mantra often down (69 %
    uptime)", "No own death in 12 pulls". After kills the damage is compared with all players worldwide instead of the
    raid (see *Worldwide rank* above): the box next to the DPS has the rank of the member's best kill, and the best and
    the lowest quarter make it into the strengths and weaknesses ("Damage better than only 22 % of the Assassins with
    similar CP worldwide (NotMeter: Eternal Ludra, 250–275k CP, 830 players, median 71.2k/s)"); not for clerics.
  - *Deaths*: a card per member with every death by cause, whose fault it was and in which pulls, the most own
    deaths first; below, the deaths by cause for the whole raid:

    ```
    Ranger 1 – Ranger | 28 deaths in 15 pulls · 22 own
    - 7× Stomp and spikes – own mistake – pulls 4, 5 (2×), 7, 9, 10, 14
    - 3× Attack #220 – individual – pulls 8, 14, 15
    - 6× Red orb (not collected) – group mechanic – pulls 1, 2, 4, 7, 12, 13
    - 3× Died in a wipe – not counted – pulls 2, 5, 14
    ```

    *own mistake*: a mechanic one can dodge; *individual*: another attack (still the player's own death, the game data
    only knows it as "Attack #…"); *tank hit*; *group mechanic* and *died in a wipe* are not counted. A click on a card
    copies it for Discord.
  - *Group*: the boss HP left after every pull (the progress of the evening; a click on a pull opens it) and every
    member's DPS per pull.
  - *History & bests*: best kill per boss, your best DPS and the last boss fights.
  - **Copy for Discord** (short Markdown text), **Copy deaths** (every member's card as text) and **Save as HTML**
    (one page to share, with the death cards).

  Fair to the players: deaths in a wipe and deaths by group mechanics are not held against anyone. A wipe starts a
  few seconds before most of the raid (70 %) is dead *at the same time*: who died early in a long pull and was
  resurrected does not count towards it. A player counts as dead until the next key press. DPS counts only while the
  player was alive and is compared with the same class (or the raid median); players who were barely there are left
  out of the ranking. The active time counts key presses only: what the game sets off by itself (a chanter's mantra
  pulsing every second, passives, procs, the follow-up hits of a skill) does not make anyone look busy. The mechanic
  names come from the raid announcer (`src/Meter/data/mechanics.json`).
- **Streamer mode** (menu → *Streamer mode (no player names)*): other players appear as class and number ("Cleric 2"),
  you as "You", in the meter, the details, the analysis and the copied texts.
- **Ping:** not in the meter; the kit's Ping module shows it in a small box of its own.
- **Summons, traps and effects** (spirits, Bittercold Wind, Divine Aura …) count for the player who cast them.
- **Checked against the game:** on recordings of dungeon runs and the Ludra raid, the damage counted on a boss matches
  the HP it lost to 100.0–100.5 % (the rest is the overkill of the last hit).

> **Warning:** According to another tool author, NCSOFT support considers software that reads game data a violation of
> the terms of service. **Use at your own risk.**

## Switching it on

In the kit window, turn on the switch on the **DPS meter** card. It is already on at the first start. How to install
the kit (and Npcap) is described on the [main page](../../README.md).

Play Aion 2 in **borderless window** mode; exclusive fullscreen hides overlays. If the game was already running,
change the zone or teleport once so the meter sees your character.

The meter appears at the top right of the screen as soon as the module is on. While it is on, its card in the kit
window has the buttons *Show meter* / *Hide meter*, *Raid analysis* and *History & bests*. In the quick bar, a click
on **DPS** switches the meter on or off.

The meter's menu is in four places:

- a right-click in the meter, or the menu button in its header;
- the **⋯** button on the meter's card in the kit window;
- the **DPS meter** submenu in the kit's tray menu (it also has *Switched on*);
- a right-click on **DPS** in the quick bar.

| Key | Effect |
|---|---|
| Ctrl+Alt+D | show / hide the meter |
| Ctrl+Alt+N | new fight |
| Ctrl+Alt+L | click-through on / off (clicks go through the meter to the game, nothing on it can be clicked) |

The keys work only while the module is on. If another program already uses one of them, the meter leaves that key out.

Drag the header to move, drag the edges to resize, use the mouse wheel to scroll the rows. The buttons at the top
right of the meter are: menu, new fight, lock, hide. Locked, the meter stays where it is (no moving or resizing), its
tabs, players and buttons still work.

In the menu: *Show meter* / *Hide meter*, *New fight*, *Clear all fights*, *Copy summary* (the top 12 rows of the tab
as text), *Raid analysis (pull by pull, strengths and weaknesses) …*, *History and personal bests …*, *Lock in place (no moving
or resizing)*, *Click-through (clicks go to the game)*, *Show only during fights (and 30 s after; Ctrl+Alt+D shows the meter for 30 s in
between)*, *Opacity* (100 % to 40 %), *Text size* (80 % to 150 %), *Fight ends after* (4 to 30 s without a hit, 8 s by
default), *Boss bar (HP and time to kill)*, *Enrage bar (kill in time? Ludra: 10 min)*, *Time to kill from the DPS
of*, *Boss fights: % of the boss's max HP (loot needs 5 %)*, *Current DPS (last 5 s, light blue)*, *Streamer mode (no
player names)* and *Skill icons in the details*. The menu inside the meter also has *Errors Daeva Kit …* (opens the kit window) and *Switch the DPS meter
off*.

**Skill icons** are loaded once from NCSOFT's game data server (`assets.playnccdn.com`) and kept in
`%APPDATA%\DpsMeter\icons` (about 10 KB each). Menu → *Skill icons in the details* switches them off.

**Settings and the error log** are in `%APPDATA%\DpsMeter`; in the kit window, **Folders ▾** → *DPS meter (fights,
history, settings)* opens it. If something goes wrong, the file `errors.log` from this folder helps. Settings, history
and names of the former standalone `DpsMeter.exe` are in the same folder and stay as they are.

**Updates:** the meter has no updater of its own; it is updated with the kit (*Automatic updates* and *Check for
updates* in the kit window). The kit does not install an update while the meter sees a fight or you are in a dungeon
or raid.

## Who is counted

- You always, with your summons, traps and effects.
- In dungeons and raids every player of the instance.
- In the open world your party and force members (the game sends their HP), and other players on enemies you are
  fighting yourself.

Player names are kept for 6 hours (`%APPDATA%\DpsMeter\names.json`): after the meter or the kit restarts, the players
around you have their names again instead of a class and number such as "Cleric #1234".

**Limits:** Healing is less exact than damage: known heal skills and heals over time count, shields and potions do not.
Hits of an effect whose cast was not seen (e.g. the meter was switched on mid-fight) are shown as "Others".

**Buffs:** the game sends who has which buff from whom and for how long, but not how strong it is. So the meter shows
uptime and the damage dealt *while* a buff was up, not the extra damage the buff caused. The same goes for debuffs that
weaken the boss; only their damage over time is their own damage. The buff ranking counts only
party buffs, each hit once per player who had a buff on the attacker; debuffs on enemies (including damage over time
and taunts) would push everything else aside there, so they have a tab of their own, ranked by uptime. There the uptime is
measured on the bosses (else the enemy hit hardest), from the first hit on them to their death; in the buff details on
each debuff's main target (the enemy hit hardest of those it was on).

## After a game update

The packet ids (opcodes) of the game are in `src/Meter/opcodes.json`, one table for the whole kit: meter, raid
announcer, cube radar and character tracker (`Op` and `Frame` in `src/Core/Protocol/Opcodes.cs`). When a game patch
changes them, the kit loads the new table from this repository by itself (at the start and every 6 hours, as long as
the kit's automatic updates are on), without a new program version; the radar takes it over while it runs. Your own
table in `%APPDATA%\DpsMeter\opcodes.json` (same format, only the changed ids) wins over both; for the radar, an own
`%LOCALAPPDATA%\CubeRadar\config\radar.json` keeps its own ids. Names an older kit does not know are skipped, so the
table can grow. When the game talks but hardly any of its frames is known (`OpcodeHealth`), the kit window says so.

## Testing without the game

```
DaevaKit replay <file.pcapng> --only meter [--speed 4]
                                       play a recording in the meter
DaevaKit meter report <file.pcapng …> [--skills] [--buffs] [--ttk] [--deaths] [--min 20] [--diag]
                      [--from seconds [--cold]]
                                       every fight as text, boss damage against boss HP;
                                       --buffs buffs and debuffs, --ttk time to kill against the kill,
                                       --deaths the last seconds before every death, --from a meter switched
                                       on that late (with what the kit keeps; --cold without)
DaevaKit meter analysis <file.pcapng …> [--boss name] [--markdown] [--html file] [--images folder]
                        [--pulls] [--story] [--pull N] [--anonymous] [--global]
                                       raid analysis: every pull, strengths and weaknesses of every member
DaevaKit meter preview <file.pcapng> [--fight N] [--player name] [--buffer name] [--at seconds]
                       [--out folder] [--anonymous] [--global]
                                       meter and details as PNG images
```

- `report --min 20`: fights shorter than this many seconds are left out (boss fights are always shown).
- `analysis --global`, `preview --global`: with the worldwide rank of the kills (fetches NotMeter's boards first).
- `analysis --images folder`: the tabs of the analysis window as PNG (`--pull N`: the pull to show, else the one that
  got furthest); `--pulls`: one line per pull; `--story`: every pull as in *What happened*. `--html`: every pull as a
  section to open (timeline, lanes, what happened with the recaps, mechanics; hover the marks for details), then the
  summary.
- `preview --at seconds`: stops the replay that many seconds into the fight, to show a running fight with the boss bar;
  `--out`: the output folder (default: a `vorschau` folder next to the recording).
- `--anonymous`: made-up names, as in streamer mode.

Recordings of the [raid announcer](../ansager/README.md) (`%APPDATA%\RaidAnsager\captures`) and of the
[cube radar](../radar/GUIDE.md) (`%LOCALAPPDATA%\CubeRadar\captures`) work as they are.

## Code

How to build the kit is described on the [main page](../../README.md). Capture, TCP reassembly and framing come from
the shared core in `src/Core`, which started as the core of the cube radar ([technical notes](../radar/TECHNICAL.md)).

| Path | Content |
|---|---|
| `src/Meter/Protocol/CombatDecoder.cs` | frames → events: hit `04 38` (amount, crit, back/front, perfect, double, multi, block/parry), damage/heal over time `05 38`, cast `02 38`, spawn with owner `41 36`, death `04 8D`, HP `00 8D`, zone `01 40`, buffs `2A 38` / `2B 38`, buff ended `0E 92`, party / force HP `1B 92` / `2B 96`, pong `03 36` |
| `src/Meter/opcodes.json` | the packet ids above; the meter loads newer versions from GitHub (`src/Meter/App/OpcodeUpdate.cs`) |
| `src/Meter/App/MeterModule.cs` | the meter as a kit module: start and stop, hotkeys, menu, card buttons |
| `src/Meter/Meter/RaidAnalysis.cs` | the raid analysis: strengths and weaknesses, deaths by cause, pulls |
| `src/Meter/App/AnalysisForm.cs`, `src/Meter/App/AnalysisCanvas.Pulls.cs`, `src/Meter/App/RaidText.cs`, `src/Meter/App/RaidHtml.cs` | the analysis window (the pull by pull tab on its own), as Discord text and as HTML page |
| `src/Meter/App/History.cs` | boss kills and dungeon runs, personal bests (`%APPDATA%\DpsMeter\history`) |
| `src/Meter/Meter/Buffs.cs` | buff and debuff intervals, uptime |
| `src/Meter/Meter/Entities.cs` | players, summons and effects and who they belong to |
| `src/Meter/Meter/MeterEngine.cs` | fight detection, counting rules, views for the windows |
| `src/Meter/App/MeterForm.cs`, `src/Meter/App/DetailForm.cs` | the meter overlay with the boss bar, the skill and buff details |
| `src/Meter/App/SkillIcons.cs` | skill icons from the game data CDN, cached locally |
| `src/Meter/App/ClassIcons.cs`, `src/Meter/assets/classes/` | class icons of the game, embedded in the program |
| `src/Meter/data/` | skill, NPC and dungeon names and the icon table, built with `tools/meter/make_data.py`; `mechanics.json`: boss mechanics from the raid announcer |

## License

GPL-3.0. Skill, NPC and dungeon data come from
[cyberbadger6969/aion2-dps-meter](https://github.com/cyberbadger6969/aion2-dps-meter) (GPL-3.0), which takes them from
[A2Tools-DPS-Meter](https://github.com/taengu/A2Tools-DPS-Meter) (GPL-3.0). Packet layouts come from aion2-dps-meter and
HamMeter-Aion2; the buff layouts from [aion2dps](https://github.com/TheLoop705/aion2dps) and
[AIon2-Dps-Meter](https://github.com/Kuroukihime/AIon2-Dps-Meter) (both GPL-3.0), checked against own recordings.
Skill icons are not part of this repository: the program loads them from NCSOFT's game data server, the icon names
follow A2Tools-DPS-Meter. The class icons in `src/Meter/assets/classes` are the official ones of the game, taken from
[HamMeter-Aion2](https://github.com/NennMichSchinken/HamMeter-Aion2). Game content, names and icons belong to NCSOFT.
