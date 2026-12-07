# Raid announcer

A module of the [Errors Daeva Kit](../../README.md).

Calls out what the boss is doing in **dungeons and raids**: by voice, warning tone and text on top of the game, with
boss HP, fight time and countdown bars for skills that come at regular intervals.

![The announcer's overlay: boss HP, callout and countdown](overlay.png)

- **Every dungeon boss:** its skills are read out by their in-game name as soon as it starts them (e.g. "Drana Wave",
  "Explosive Crystal"), each skill at most once every 20 seconds.
- **Bosses with a boss mod**, first of all the raid **Ludra**: own callouts with timings measured in real raids
  ("Jump", "Out of the middle", "Bingo check in 5"), countdown bars, callouts per role (tank, healer, DPS).
- **Learned countdowns** for 17 dungeon and nightmare bosses so far, e.g. Ultimate Berk "Wave of Fury in 3" (8.4 s
  after its wind-up), Divine Auldor "Tempest Strike in 5", Zikel's Apparition "Attack 431" (10 s after the pull, hit in
  12 of 13 casts). All difficulty levels of a boss count together. Boss skills without a name in the game data are
  called "Attack" plus the last digits of their code. Only the important ones are spoken, the others are silent bars.
- **English:** callouts, skill and boss names, menu and overlay are in English, spoken by an English Windows voice
  (see [English voice](#english-voice)).
- A fight log for every pull, which new boss mods and timers are built from.

## How it works

The announcer **only reads** the network traffic of Aion 2, like Wireshark (Npcap). From it, it sees which skill the
boss uses, how much HP it has and when the fight starts and ends. It changes nothing in the game, reads no memory and
presses no keys. The announcer goes online only to upload the fight logs, and only when you click it. Updates come with
the kit.

> **Warning:** According to another tool author, NCSOFT support considers software that reads game data a violation of
> the terms of service. **Use at your own risk.**

## Switching it on

In the kit window, flip the switch on the **Raid announcer** card (it is on at the first start), or click
**Announcer** on the quick bar. How to install the kit is described on the [main page](../../README.md).

Play Aion 2 in **windowed or borderless** mode. In exclusive full screen the overlay stays behind the game; the voice
still works.

### English voice

The announcer always speaks English, so Windows needs an English voice. If none is installed, the kit shows a notice
when the announcer is switched on. Add one under **Windows Settings → Time & language → Speech → Add voices**. Then
switch the announcer off and on again: it picks an English voice by itself. **Voice** in its menu lists the installed
voices, English ones first.

## Controls

| Key | Effect |
|---|---|
| **Ctrl+Alt+O** | Move the overlay (drag it with the mouse, then press Ctrl+Alt+O again) |
| **Ctrl+Alt+M** | Mute on/off |
| **Ctrl+Alt+T** | Test callout |
| **Ctrl+Alt+K** | Mark the last boss attack as important (see below) |

The keys work only while the announcer is switched on. While it is on, its card in the kit window also has the
buttons **Test callout**, **Move overlay** and **Mute**.

The announcer's menu opens with the **⋯** button on its card in the kit window. It is also in the kit's tray menu
under **Raid announcer**, and on a right-click on **Announcer** in the quick bar.

| Item | Effect |
|---|---|
| Move overlay, Mute, Test callout | the same as the keys above |
| Mark the last boss attack as important (Ctrl+Alt+K) | see "Help build countdown timers" |
| My role | All callouts, Tank, Healer or Damage (DPS): callouts meant only for another role are skipped |
| All dungeon bosses (also without a mod) | off = the announcer reacts only to bosses with a mod (Ludra, learned timers) |
| Learned countdown timers | the countdowns learned from the fight logs (see above) |
| Read out unknown boss skills | reads out skills that have no callout of their own by their in-game name; turn it off if it talks too much (boss HP and overlay stay) |
| Warning tones, Voice, Volume, Speech rate, Overlay size | |
| Save raid recordings (for the analysis) | records only in raid zones with a mod (Ludra). The DPS meter builds its [raid analysis](../meter/README.md) from them, and the callouts can be improved with them. The files stay on your PC |
| Reload mods, Open mods folder | see "Installing a mod update"; the grey line above them lists the loaded boss mods |
| Open fight logs | a readable log with timeline for every pull |
| Upload logs for the timers, Export logs as zip (desktop) | see "Help build countdown timers" |
| Open raid recordings | the folder with the raid recordings |

Updates come with the kit (**Automatic updates** and **Check for updates** in the kit window). The kit never installs
an update during a boss fight or inside a dungeon.

The announcer keeps its settings, fight logs, raid recordings and your own mods in `%APPDATA%\RaidAnsager`. In the kit
window, **Folders ▾ → Raid announcer (fight logs, mods)** opens it.

## What is called out

- In dungeons without a mod: the name of every boss skill as soon as the boss starts it. Normal attacks are not called
  out. The top of the overlay shows boss name, HP and fight time.
- With a mod (Ludra): a note at the pull, own texts for known skills, and warnings with countdown bars when an attack
  can be seen coming (e.g. "Jump" after the orbs, "Bingo check in 5").
- "*Boss* defeated" at the end.

Important: between the start of a skill and its hit there are often only 0.5–2 seconds. The callout helps most with
skills that have a longer wind-up, and as a reminder of what is happening. What to do against a skill is only said
when there is a mod for the boss.

Since announcer version 0.7.0 the Ludra callouts come from our own recordings of the reworked raid (kill on
2026-11-12). Rahu and Ketu are partly still based on guides. Since 0.8.0 Ludra hard (zone 600083) has its own callouts
for Ketu and Ludra from our hard raids of 2026-11-21 and 2026-11-23 (different phase-1 rotation, orb check, tail swipe
warning, "Block in 3" after the lasers). New versions come with the kit's updates.

## Help build countdown timers

Countdowns like "Backstab in 3" are learned from many pulls by many players. A boss skill gets a timer when it comes
at a fixed cooldown or at a fixed gap after another boss skill, in at least 75 % of the recorded casts.

1. **Just play** with the announcer switched on. Every dungeon and raid boss fight is logged automatically.
2. **Press Ctrl+Alt+K right after an attack that matters**, e.g. a back attack you want to see coming. Marked attacks
   get a timer first. Attacks that killed someone count as important automatically.
3. **Upload the logs:** in the kit window **⋯** on the announcer's card → **Upload logs for the timers**. One click is
   enough. Only logs that were not sent before are uploaded, without player names. Without internet,
   **Export logs as zip (desktop)** puts the same on your desktop.

The upload service is a small Cloudflare Worker ([`server/upload-worker`](../../server/upload-worker)): zips up to
20 MB, 30 uploads per day and network, no IP addresses stored. How the raid lead turns the uploads into timers is
described in [MODS.md](MODS.md#countdown-timers-from-many-logs). The next version then brings the learned timers to
everyone.

## Installing a mod update

Put the new `ludra.json` into a folder **`mods` next to `DaevaKit.exe`**, or copy it into the folder that
**Open mods folder** opens. Then choose **Reload mods** in the menu, or switch the announcer off and on again. The
file with the highest `version` always wins.

How a boss mod is written is described in [MODS.md](MODS.md). The built-in Ludra mod is
[`src/Ansager/mods/ludra.json`](../../src/Ansager/mods/ludra.json).

## Commands

For testing and for building mods (output in the console):

| Command | Effect |
|---|---|
| `DaevaKit replay <file.pcapng> [--speed 4] [--only meter,ansager,radar,ping]` | play a recording in the switched-on modules, with overlay and voice |
| `DaevaKit ansager analyze <file.pcapng …> [--out <folder>]` | boss fights: logs, statistics, draft mod; also takes fight logs (`.jsonl`), folders and zip exports |
| `DaevaKit ansager preview <file.pcapng> [--mod <file>] [--all]` | no sound: list of callouts and overlay images; `--all` also covers dungeon bosses without a mod |
| `DaevaKit ansager check` | load and check the boss mods |
| `DaevaKit ansager voicetest [file.wav]` | speak a test sentence with the first English voice into a WAV file |

Without `--out`, `analyze` and `preview` write to a new folder inside the fight logs folder. What they write is
described in [MODS.md](MODS.md).

## If something goes wrong

- **"Npcap is not installed" / "Npcap missing (npcap.com)":** install Npcap (see the [main page](../../README.md)) and
  start the kit again.
- **No sound:** check whether mute is on (Ctrl+Alt+M; the overlay then shows MUTED), then test with Ctrl+Alt+T. The
  sound goes to the Windows default device. Without an English voice, see [English voice](#english-voice).
- **No overlay in the game:** set Aion 2 to windowed or borderless.
- **"no network adapter carries the game connection (VPN?)":** this can be caused by a VPN.
- Errors are written to `%APPDATA%\RaidAnsager\errors.log`. Please send this file to the raid lead.
