# FINDINGS – Aion 2 Hidden Cube Radar

Running log of all findings. Goal: after a patch, a later session can pick up right here.

## Conventions

- **Opcodes** are written as the two bytes as they appear on the wire: `41 36` (in JSON/code: `"4136"`).
  Numbers in bodies are little-endian. `varint` = LEB128 (max. 5 bytes).
- **Status of each statement:**
  - **CONFIRMED**: proven on our own captures. Capture, date and client build are given.
  - **OBSERVED**: seen in our own captures, but not yet checked specifically (e.g. without a marker, or only once).
  - **COMMUNITY**: consistent across several reference repos, not yet checked against our own data.
  - **HYPOTHESIS**: only one source, or no evidence of our own at all.
- Captures are in `captures/<yyyyMMdd_HHmmss>/` (not in Git, they contain player data). Fixtures cut from them
  are in `fixtures/` (in Git) and run as tests.

## Environment and client version

| What | Value | As of |
|---|---|---|
| Client | Steam, AppID 3393110, **buildid 25800038**, `LastUpdated` 1791530351 (≈ 2026-10-09) | 2026-10-13 |
| Path | `<Steam library>\steamapps\common\AION2\Aion2\Binaries\Win64\AION2.exe` | 2026-10-13 |
| Processes | two `AION2.exe` (game ~5.6 GB RAM, helper ~66 MB), connected to each other via `127.0.0.1:51484 ↔ 51485` | 2026-10-13 |
| Game connection | `<LAN-IP>:<Port> → 193.202.112.106:13328`, directly over the Wi-Fi adapter, **no** loopback/VPN | 2026-10-13 |
| Npcap | 1.84, `AdminOnly=0` (runs without admin), `LoopbackSupport=1` | 2026-10-13 |

## CONFIRMED

Source for everything in this section: `captures/20261013_112703` (24.8 s live, character in combat, map unknown,
build 25800038). The capture started in the middle of the stream, without a SYN.

### B1. Transport and direction (2026-10-13)
- The server sends from TCP port **13328**. The server→client stream is unencrypted and can be decoded directly.
- Flow detection via heartbeats (≥ 3× `0E 00 36` on port 13328) recognised the stream right away.

### B2. Framing (2026-10-13)
`varint len, [flag 0xF0..0xFE], payload` with size on the wire = `len + varint bytes − 4`.
- Evidence: 1,845 frames, **0 resyncs**, 0 broken bundles, 0 TCP gaps.
- Two independent decoders give **frame-for-frame identical** results (opcode, origin, path, flag, body):
  C# (`FrameDecoder`, based on cyberbadger) and Python (`tools/a2wire.py`, written independently).
  Check with `tools/crosscheck.py`.
- **1-byte varint** (heartbeat): `0e 00 36 b9 38 96 34 a1 01 00 00` → 14 + 1 − 4 = 11 bytes.
- **2-byte varint** (LZ4 bundle): `bd 03 ff ff ba 02 00 00 e0 0f …` → len 445, 445 + 2 − 4 = 443 bytes
  = 2 (varint) + 2 (`FF FF`) + 4 (raw_size 698) + 435 (LZ4 block). Normal frames with a 2-byte varint did not occur in
  this capture (largest frame: 106 bytes).
- Flag byte `F0..FE`: did **not** occur in this capture. The decoder supports it anyway.
- `00` padding between frames: skipped.
- When joining in the middle of the stream, exactly 15 bytes up to the first heartbeat were discarded. This is expected.

### B3. Heartbeat `00 36` (2026-10-13)
- Body: u64 server Unix ms. Example `b9 38 96 34 a1 01 00 00` = 1791883622585 = 2026-10-13 09:27:02.585 UTC.
- Rate **20.00/s**, so one heartbeat every 50 ms. The span of the server clock (24.8 s) matches the span of the
  capture clock (24.8 s).

### B4. LZ4 bundles (2026-10-13)
- Payload: `FF FF, u32 raw_size, LZ4 block` in block format, without a frame header. Decoding gives exactly `raw_size`
  (698 bytes), containing 31 inner frames (among them `84 56`, `04 38`, `a6 ff`, `1e 56`, `04 8d`). Nesting depth 1.
- Bundles are rare: 1 bundle in 24.8 s. Bundles embedded in packet bodies: 0.

### B5. Hidden cube = object spawn `34 36` with template **1200039** (Verteron) (2026-10-13)
Source: `captures/20261013_114345` (317 s, Verteron, build 25800038, 0 resyncs/gaps). You opened two cubes with a
key. Fixture: `fixtures/cubes/2026-10-13_verteron_two_cubes.json`, test `CubeFixtureTests`.

```
cube 1: e5 ff 03 | 04 00 | a7 4f 12 00 | 00 1d 44 c7  80 a5 f6 47  00 64 71 46 | 00 00 00 00 | 00 00 00 00 | 01 01 01 |
        aa e4 a5 34 a1 01 00 00 | 00 x10 | 2c 4d 45 02 07 00 00
cube 2: 86 8d 02 | 04 00 | a7 4f 12 00 | a0 b4 47 c7  b2 6c 03 48  00 de 96 46 | 00 00 00 00 | 00 24 90 43 | 01 01 01 |
        4a b6 a7 34 a1 01 00 00 | 00 x10 | 2c 4d 45 02 07 00 00
```
(Body without opcode.) Layout: `id varint | kind u16 (04 00) | template u32 | x y z f32 | f32 | heading f32 |
3 bytes | created u64 ms | …`.
- Cube 1: id 65509, (−50205.0 / 126283.0 / 15449.0), heading 0. Cube 2: id 34438, (−51124.6 / 134578.8 / 19311.0),
  heading 288.3.
- **Independent confirmation:** in x/y, both positions lie **exactly** (0 units apart) on th.gl cube spots in
  Verteron: `hidden_cube@126283:-50205` and `hidden_cube@134579:-51125` (z is 47 and 21 units above the spot).
  No object of any other template comes closer than 460 units to any of the 3,722 spots in the three captures.
- The Cube Watch template 1301199 (`0x0013DACF`) did not occur in any capture. According to the th.gl comparison it
  belongs to Altgard. **So the cube templates differ per zone.** Eltnen and Morheim are still unknown
  (`config/cubes.json`).
- `created` (hypothesis from O1): cube 1 was created 161 s and cube 2 54 s before the first sighting. So both
  already existed when they were reported. Whether the timestamp really marks the respawn is still open.

### B6. Opening and removing a cube (2026-10-13, 2×)
```
38 36  e5 ff 03 dc 47 01                         opening starts: object 65509, actor 9180 (= own character), 01
3a 36  e5 ff 03 dc 47 01 00 00 00 23 c5 9a 25    done after 4.25 s: count 1, item 0x259AC523
1e 56  (in LZ4 bundle, +46 ms) 01 e5 ff 00 00 | object xyz | drop xyz | … | item u32 | count u32 | …
35 36  e5 ff 03 04 03 00                         removed, reason 04
1f 56  (in LZ4 bundle, +1 s) 01 e5 ff 00 00 | u32 | drop-id u32 | …
```
- The second cube runs exactly the same way (4.25 s; the same `01 00 00 00 23 c5 9a 25`).
- The `3a 36` ending `01 00 00 00 23 c5 9a 25` is byte-identical to Cube Watch's real cube vector (Altgard).
  Other opened objects (gathering points) end in `00 …` or `01/02/03 00 00 00 00 00 00 00`. HYPOTHESIS: count 1 +
  item 0x259AC523 is the consumed Hidden Cube Key.
- Loot `1e 56`: 7 and 9 entries with cube ID and cube position. Among the quantities are **1000, 5, 120 and 10**. That
  matches the rewards that research says are guaranteed (1,000 soul crystals, 5 Soul Codex, 100–200 Power Shards,
  10 Silentium).

### B7. Own position via `2a 38` (2026-10-13)
- Rule (Cube Watch): the body ends with `entity varint (= the first id) | 01 00 | x y z f32`. In the session there
  were 26 hits for our own id 9180, so roughly one every 2–15 s.
- Evidence: when the cubes were opened, the last position report before that was **195 and 234 units** from the cube
  (2.7 and 1.3 s before opening started). At 1 unit = 1 cm that is about 2 m. That matches the interaction range
  and supports cm as the unit.
- The rule now and then also matches other ids (5471 2×, 12390 3×). Our own id is the one with the most
  hits; better still, take the one from `33 36`.
- Our own entity ID was 9180 in all three sessions (11:27, 11:41, 11:43).

### B8. Send radius for cubes: ≈ 9,700–10,500 units in the plane (≈ 100 m) (2026-10-13, 4 measurements)
Addendum from `radar_20261013_122710`:
- Cube 52651: our own position is from 0.1 s before the report, distance **9,689**.
- Cube 37048: interpolated **9,680**.

A cube that spawns directly within view range (B10) does not count as a radius measurement. The first series of
measurements: the position at the time of the first `34 36` is interpolated linearly between the neighbouring `2a 38`
reports (`tools/radius.py`):

| Cube | first report | last position before | first position after | interpolated 2D / 3D |
|---|---|---|---|---|
| 65509 | 11:46:50.211 | −14.2 s: 13,454 | +0.2 s: 10,363 | **10,395** / 10,663 |
| 34438 | 11:47:02.412 | −2.5 s: 13,738 | +1.8 s: 8,602 | **10,548** / 11,178 |

- The 2D values are closer together than the 3D values. So the server probably checks a planar distance.
- Other objects have their own radii, different per template (median entry/exit):
  - many 12xxxxx and 1500004: ≈ 5,000 / 6,500
  - 1500000: ≈ 10,300 / 11,900 (the same class as the cubes)
  - 1100001: ≈ 24,000 / –
  
  Cube Watch's "~15,000" does not match our values.
- Open: the exit radius for cubes (`35 36` reason `01`). There has not yet been a cube sighting without opening.

### B9. Second cube variant in Verteron: template **1200041** (2026-10-13)
Source: `captures/radar_20261013_122710` (665 s, Verteron, build 25800038). Fixture:
`fixtures/cubes/2026-10-13_verteron_1200041_teleport.json`, test `TeleportFixtureTests`.
```
34 36  c3 af 03 | 04 00 | a9 4f 12 00 | 23 99 8a 47 d3 e5 c1 47 …   id 55235, template 1200041, (70962, 99276, 8796)
38 36  c3 af 03 dc 47 01                                            opening by us (9180)
3a 36  c3 af 03 dc 47 01 00 00 00 23 c5 9a 25                       done: count 1, item 0x259AC523 (as in B6)
35 36  c3 af 03 04 03 00                                            removed, reason 04
```
- The position matches the th.gl spot `hidden_cube@99276:70962` **exactly** (0 units, z included).
- So the cube templates also differ within one zone (1200039, 1200041). The radar learns unknown variants at
  runtime. It did so live through a spot match, before 1200041 was in `config/cubes.json`.

### B10. `created` in the spawn is the spawn time (2026-10-13)
Cube 55235 has `created` = 12:36:09.792. It reached us 1 s later, while we stood 46 m away. Had it existed earlier,
it would have been sent earlier, because we were within view range. The other four cubes were 54–161 s old at the
first sighting. At that time we stood 112–589 m away, so they already existed. That is why the radar shows
"exists since".

### B11. Another player opens a cube before us (2026-10-13)
Cube 52651 appeared at a distance of 97 m. 6.5 s later player 9019 started to open it (`38 36` → `3a 36` with the
key item → `35 36` reason `04`). The radar correctly reported "opened (by player 9019)".

### B12. Freshly spawned cubes arrive immediately, even when standing still, and are highly contested (2026-10-13)
Source: copy of `captures/radar_20261013_125039` (30 min, 0 resyncs/gaps). You mostly stood still.

| Cube | `created` | first `34 36` | distance to you | opened by | after spawn |
|---|---|---|---|---|---|
| 36443 (1200039) | 13:05:08 | 13:05:09 | 81 m | us (9180) | 27 s |
| 64044 (1200039) | 13:08:24 | 13:08:25 | 89 m | player 5709 | 18 s |
| 24285 (1200039) | 13:18:44 | 13:18:45 | 82 m | player 3612 | 20 s |

- A cube that spawns within view range is sent 1 s after the spawn, even if you do not move.
  The radar (replay of the same data) reported all three immediately.
- 1 s after the spawn, player 3612 stood **94 m** from the cube, and 20 s later they had it open. So they walked
  there without hesitating. That suggests that others use such tools too. It cannot be proven.
- On the question whether standing still AFK prevents detection: **no**. The two cubes were not missed, they
  were opened by others within 18–20 s.

### B13. How long cubes stay (2026-11-28, analysis of our own sightings database)
Source: `radar.db` of the release exe (`%LOCALAPPDATA%\CubeRadar\data`), 181 sightings from 2026-10-17 to 2026-11-25
(176 Verteron, 5 Altgard?). Reason: a tester wanted to hide cubes that cannot be collected, or let them expire after
10 min.

| opened cubes (164) | median | p75 | p90 | maximum |
|---|---|---|---|---|
| spawn (`created`) to opened | 35 s | 102 s | 286 s | 3,400 s (57 min) |
| first sighting to opened | 17 s | – | 39 s | 284 s (4.7 min) |

- You opened 103 of the 164 yourself. 8 cubes had already stood for 10–57 min when they were opened, all opened by
  you and all first seen only 12–58 s before: remote spots where nobody came by for a long time.
- **Conclusion:** an expiry time counted from the spawn would discard exactly these cubes too early. Counted from the
  last update (sighting, sent again, status change), even a limit of 5 min would not have discarded any of the 164.
  So the radar uses 10 min from the last update (`CubeExpireMinutes`, `RadarEngine.ExpireMinutes`).
- 17 sightings ended without opening: 10 out of view, 4 visible (end of session/zone change), 3 gone.

### B14. New cube type **1201756** at new spots, plus **1200040** (2026-12-02)
Sources: tester session `radar_20261202_121601` (7 h, 0.11.0, not in the repository: the log contains the
Windows user name), own session `captures/radar_20261202_144808`, own `radar.db`. Fixture:
`fixtures/cubes/2026-12-02_verteron_1201756_new_spots.json`, tests in `CubeFixtureTests`.
```
34 36  c1 c0 01 | 04 00 | 5c 56 12 00 | 89 3c 80 43 0c 4d 86 c7 00 00 8c 44 …   id 24641, template 1201756, (256, −68762, 1120)
38 36  c1 c0 01 b1 67 01                                                      opening by 13233
3a 36  c1 c0 01 b1 67 01 00 00 00 23 c5 9a 25                                 done: count 1, key 0x259AC523
35 36  c1 c0 01 04 03 00                                                      removed, reason 04
```
- In the 7 h session, cubes were opened with the key 11 times, all in map 1010 (Verteron): 1200039 (5×),
  1200041 (3×), 1200040 (1×), **1201756 (2×)**. No other unknown type got the key.
- **1201756** does not occur in our own `radar.db` before 2026-12-02. All 3 known instances (2 tester, 1 own) stand
  **17–49 m away from any th.gl Verteron spot** (1,730 / 3,256 / 4,923 units). The known types, in contrast, stand
  on th.gl spots to within 0–1 unit. So these are new cube spots that the spot list does not know.
- **1200040** stood within 0–1 unit of a th.gl spot in all 13 cases (8 in our own `radar.db` since 2026-11-03,
  5 tester) and was opened with the key every time. It was still missing from `config/cubes.json`.
- Consequence in 0.11.0: the release exe has no spot list (`spot list: none` in the log) and learns unknown types
  only when someone within view range opens such a cube. For the tester, the first 1201756 cube stood in view for
  72 s without being reported, until 13233 opened it. After that (type learned, stored in `radar.db`) the
  second one came right at its spawn.
- Both types are now listed as `verified` in `config/cubes.json` and in the defaults of `RadarConfig`.

## Phase 2: Own position (CONFIRMED, 2026-10-13)

All three captures were analysed (`112703` combat 25 s, `114103` 111 s, `114345` Verteron 317 s), own
entity 9180. Tools: `tools/selfscan.py`, `tools/selftrack.py` and `tools/ringfix.py`. Parser:
`PositionMessages` (C#). Fixture: `fixtures/selfpos/2026-10-13_position_sources.json`, including negative cases.

### P1. The server does not send our own movement back
The f32 triplet scan ran over every frame, every opcode and every offset, in bundles too, compared against the
reference track from `2a 38`. In `1a 37`, `1b 37`, `1c 37` and `29 37` it only finds positions of **other**
entities: mobs, another player (id 1202) and a summon (26082). Our own id 9180 never appears in the first field there.
`29 37` is a movement with a velocity vector: `id, flags (u8, odd → +1 byte), x y z, vx vy vz, u16`.

### P2. Four sources for our own position, all tied to events

| Opcode | Layout | Position of | Example (body hex, 112703) |
|---|---|---|---|
| `2a 38` | …, caster varint, `01 00`, x y z | caster | `dc 47 01 11 90 03 e8 03 … 23 51 96 34 a1 01 00 00 dc 47 01 00 b3 98 4a 46 a2 79 9f c7 51 3e 59 44` → (12966, −81651, 869) |
| `2b 38` | …, u64 time, caster varint, u8, u32, `02`, x y z | caster | `dc 47 13 84 03 … 28 61 96 34 a1 01 00 00 dc 47 01 17 1d d2 00 02 e7 40 4a 46 95 a1 9f c7 00 40 59 44` → (12944, −81731, 869) |
| `02 38` kind 2 | actor varint, flag varint, skill u32, seq u8, `02`, target varint, heading f32, x y z | **target** | mob 40714 casts on us: `8a be 02 00 38 9c 12 00 01 02 dc 47 97 a9 66 c1 e7 40 4a 46 95 a1 9f c7 00 40 59 44 …` → (12944, −81731, 869), identical to `2b 38` |
| `0e 38` | entity varint, `02`, target varint, u32, u8, u32, x y z, … | target | `8a be 02 02 dc 47 38 9c 12 00 01 b1 b4 e8 05 36 dc 49 46 dd 93 9f c7 00 c0 7a 44 …` → (12919, −81704, 1003) |

- **`02 38` kind 2 carries the position of the TARGET.** The median distance to the known target position is
  0 units, to the caster 160–307 (in all three sessions). This refutes TheLoop's "caster xyz".
  - So a cast gives our own position only for self-casts and when a mob attacks you.
  - Some skills carry small values instead of xyz (32-byte variant, e.g. −108/−31/−95). The plausibility check
    discards them (distance from the origin > 2,000).
- `2a 38`/`2b 38`: target and caster are almost always the same (self-buffs). In the 5 cases with a different
  target, xyz matches the caster (median 0, to the target 24).
- **Agreement between the sources** (same time window ≤ 1 s, planar): `02 38`/`2b 38` median 0,
  `0e 38`/`2b 38` 37, `2a 38`/`2b 38` 83–159. All of these are < 2 m.
- `21 36` (map load) and `23 36` (teleport) did not occur in any capture. Whether they carry xyz stays COMMUNITY.

### P3. Density: good in combat, sparse when just walking
| Session | Fixes | median interval | 90 % | max. gap | time in gaps > 10 s |
|---|---|---|---|---|---|
| 112703 (combat) | 39 / 25 s | 0.3 s | 1.9 s | 2.8 s | 0 s |
| 114103 | 29 / 111 s | 2.2 s | 10.7 s | 15.1 s | 39 s |
| 114345 (cube search) | 39 / 317 s | 3.9 s | 22.6 s | 45.5 s | **206 s** |

### P4. Plausibility of the track
- Speed between fixes: median 3.8–6.9 m/s, 90 % ≤ 23 m/s, maximum 30.9 m/s (at 1 unit = 1 cm). There are no
  jumps above 40 m/s.
- When opening the cubes: 195 and 234 units from the cube (B7).
- Tracks as images: `captures/<session>/selftrack.svg` (north up = world −Y according to Cube Watch).

### P5. Fallback heuristic "ring fix"
Objects appear (`34 36`) and disappear (`35 36` reason `01`) at template-typical radii (B8). Each such event puts
our own position on a circle around the object. At least 3 events within 2 s can be combined by least squares.
- Error against real fixes: median **307 / 1,082 / 716 units** (3–11 m). 90 % are within 401 / 9,394 / 2,995
  (sessions 112703 / 114103 / 114345).
- Limitation: the radii were learned from the same session. For this, the radar needs a growing radius table per
  template.

### P7. Map load `21 36` and teleport `23 36` carry our own position (2026-10-13, 6×)
```
21 36  0b 00 00 00 | f2 03 00 00 | 3a 03 87 00 | 00 00 00 00 | 58 72 74 c7 1c 5e a7 47 00 bc 4e 46 | 80 e3 33 43 | 02 00 …
       load count    map 1010      u32           u32 0         x −62578  y 85692  z 13231            heading
23 36  00 00 00 00 00 00 | 58 72 74 c7 1c 5e a7 47 00 bc 4e 46 | 05 00 00 00 | a8 05     (≈ 3.5 s after 21 36)
```
- For all 6 teleports (within map 1010), the next report of our own position was **0 m** away.
- Map **1010 = Verteron**, entered in `config/radar.json` under `map_zones`.
- A map load onto the same map is a teleport within the zone: the cubes stay.
- After a teleport the server removes all old objects. That distorted the radius statistics (exits at
  100,000+ units). So the radar takes no samples for 6 s after `21 36`/`23 36` and discards samples over
  30,000 units.

### P6. Hypothesis "position ping"
Every self-buff of ours produces `2a 38`/`2b 38` with our own position. A cheap self-buff on a key would
therefore be a position update at the press of a button. This is untested.

**Conclusion for the radar (phase 3):**
- The cubes are shown in absolute coordinates on a zone map. That works without our own position.
- Distance and direction relative to you are only available with a fresh fix. The age of the fix is shown.
- If there is no fresh fix, the radar shows the ring fix with an uncertainty circle.

## OBSERVED (structural, not yet checked specifically)

Same capture `captures/20261013_112703`.

### O1. Object spawn `34 36` matches the layout from Cube Watch
15 frames, all with `id varint, 2 bytes, template u32, x y z f32` and plausible coordinates. Example (wire hex):
```
3d 34 36 e1 e4 02 04 00 89 e3 16 00 19 05 47 46 42 ea 96 c7 00 c0 a2 44 00 00 00 00 00 c0 28 43
01 01 01 a8 9e 8e 34 a1 01 00 00 00 00 00 00 00 00 00 00 00 93 5b 72 31 07 00 00
```
- `3d` → 58 bytes, id `e1 e4 02` = 45665, `04 00`, template `89 e3 16 00` = 1500041,
  x/y/z = 12737.3 / −77268.5 / 1302.0, then f32 0.0 and f32 168.75 (heading?).
- After that `01 01 01` and a **u64 that is a Unix ms timestamp** (`a8 9e 8e 34 a1 01 00 00` = 1791883124392,
  499 s before receipt). Whether this is the creation time remains a HYPOTHESIS. In favour of it:
  - All static templates (1200611, 1200860, 1100001) carry the same time, 98.28 h before receipt
    (≈ 1791529839 s). That matches the Steam update / server start on 2026-10-09.
  - The templates 1500000/1500012/1500041 have times between 90 s and 2 h before receipt, so they are probably
    respawning objects (gathering points?).
  - **If this holds for cubes, the packet gives the age of a cube.**
- 2-byte field after the id: mostly `04 00`, once `0c 00` (template 1200860), once `01 00` (1100001).
- Templates seen: 1200611 (7×), 1500041 (3×), 1500000 (2×), 1500012, 1200860, 1100001. The cube template
  1301199 did **not** occur (the location is probably not a cube zone).

### O2. Object removal `35 36`
`0c 35 36 97 ff 03 01 01 00` → id 65431, reason `01`, then `01 00`. 14× reason `01`, 1× reason `04 03 00`.
- Objects with reason `01` had arrived via `34 36` before. That matches "leaves view range" while the character
  is moving.

### O3. Interaction `38 36` → removal with reason `04`
`0c 38 36 a3 d8 01 d6 19 01` → object 27683, actor 3286, `01`. The same object 27683 was later removed via `35 36`
with reason **`04`**. That matches Cube Watch's reading "opened/destroyed". The object itself arrived before the
capture started (template unknown). Actor 3286 was **not** our own character (own id = 9180, see B7), but another
player. Confirmed by B6.

### O4. NPC spawn `41 36` matches TheLoop's layout
```
6d 41 36 96 86 02 0c 20 00 35 0b 20 00 00 02 00 99 40 46 33 51 a6 c7 00 00 ee 43 71 4f 93 43
82 d1 01 b0 bd 10 b0 bd 10 64 00 00 00 …
```
- id 33558, kind `0c` (NPC), npc u32 `35 0b 20 00` = 2100021, m1 `00`, m2 `02`. So the community marker
  `00 (00|40) 02` consists of the highest byte of the npc u32 plus m1 and m2.
- x/y/z = 12326.3 / −85154.4 / 476.0, heading 294.6, then 2 bytes, then HP `b0 bd 10` = 270000, twice (cur/max).
- NPCs and objects share the same coordinate space (x 5000…31000, y −77000…−107000, z 300…4000).

### O5. Frequent opcodes that nobody has named yet
`1d 37` (14/s, 10–12 bytes) and `1c 37` (3/s, 21 bytes) are movement according to the HamMeter docs. `1b 56`,
`84 56`, `3b 38`, `3d 38` (2 bytes), `01 38` (7 bytes), `2c 38`, `35 38` are unknown. Census:
`captures/20261013_112703/census.txt`.

### O6. First look at player identity (2026-10-18, before the Abyss measurement; for the update see O7)

New offline analysis of `captures/radar_20261015_124046/raw.pcapng` with `tools/a2wire.py`:
4,828 named `45 36` records (not unique players) and one named `33 36` record.
Name prefix: `entity varint, mask u32, mask2 u8, [mask2 & 1] nameLength u8, name UTF-8`.

- Example `45 36`, entity 5840, test pseudonym `PlayerA`: after the name, the body starts with
  `16 00 00 00 01 02 00 52 45 83 8b 47 92 76 85 c7 30 37 ef 45 …`.
  That matches the Global variant with the class directly after the name, **not** the layout with
  `server u16, class u32` at this point. The flags that follow are not identified as faction/rank.
- Example `33 36`, own entity 2336: after the name
  `15 05 12 00 00 00 01 2d 00 00 00 …`; anonymised server ID 1301, class 18, level 45.
  Without a comparison in game, these field values do not yet confirm faction or rank.
- The reference parser `ref/cyberbadger6969_aion2-dps-meter/src/AionMeter.Core/Protocol/PacketParser.cs`
  handles these two identity variants explicitly (lines 493–537).
- The local **Global-EU** server list
  `ref/TheLoop705_aion2dps/tests/Aion2Dps.Armory.Tests/Fixtures/servers_global_eu.json` assigns
  1301–1322 to `raceId=1` (Elyos) and 2301–2322 to `raceId=2` (Asmodians). This is a stored web API response, not
  evidence from an enemy packet. For other players, reference parsers search for the server ID heuristically in the
  legion entry; without a legion it stays unknown. Finding just any matching u16 in the body is not enough.
- User confirmation for this extension: own faction **Elyos**; the ranks wanted are **PvP/Abyss ranks**.
  Level, class and DPS list position are not a PvP rank. No local reference parser decodes this rank.
- Two real name prefixes are stored in `fixtures/players/2026-10-15_global_identity_prefixes.json`,
  explicitly as incomplete body prefixes, not as complete frames. Names and own server are anonymised.

**Still open at the time (partly answered by O7):** a Global capture with time-marked enemies that were identified
with certainty in game, together with name, faction and visible PvP rank (ideally two different ranks).
Until this is verified, unknown bytes must not be shown as faction/rank, and players must not be classed as enemies
based only on their entity ID or a guessed server band.

**Next controlled measurement (passive only):**
1. Start in the project folder:
   `.\cuberadar.cmd dump live --seconds 180 --hotkeys "ctrl+alt+F9=enemy_visible,ctrl+alt+F8=friendly_visible"`.
   Start it before visual contact, so that the first player packet is included too.
2. Let an Asmodian you have identified with certainty come into view, select them, and write down or photograph
   their name and the PvP/Abyss rank shown in game. Press `Ctrl+Alt+F9` at the same time.
3. If possible, repeat with a second Asmodian of a different rank; mark a known Elyos as a control
   with `Ctrl+Alt+F8`. Note the visible names/ranks for each marker.
4. The new folder `captures/<timestamp>/` contains `raw.pcapng`, `frames.jsonl`, `markers.jsonl`.
   Derive faction/rank fields only from this labelled data, and test them on independent cases.

Offline extract for a known name:
`python tools/playerprobe.py captures/<timestamp>/frames.jsonl --name "PlayerName" --out captures/<timestamp>/playerprobe.json`.
The helper stores body hex, end of name and nearby markers (±10 s), but does not interpret any unknown fields as
faction/rank. It also accepts raw captures; nested frames from those have no reliable time, so they get `t: null`
and no marker. So for marker analyses, prefer `frames.jsonl`.
Tests: `python -m unittest discover -s tests -p "test_*.py"` (16 tests incl. real Global prefixes).

### O7. Abyss: two faction/rank examples with screenshot and marker (2026-10-18)

State of the first analysis for 0.9.0; additional rank/packet evidence and corrections are in O8.

Sources: `captures/20261018_201957/` (300 s, 67 player info records / 38 names, two enemy markers)
and `captures/20261018_203833/` (127 player info records / 65 named identities incl. our own).
First capture: no TCP gaps, Npcap drops, resyncs or broken bundles. No new client build number recorded.
The screenshots are named `AION2_qS0n9fJBiy.png` (20:20:25) and `AION2_zCAyHW1esD.png` (20:21:37).
The player names below are test pseudonyms of the same length. Originals and the mapping stay only in the ignored
local captures (`captures/player_fixture_names.private.json`).

| Player | Entity | Screenshot | Marker (Unix ms) | Observed rank code |
|---|---:|---|---:|---:|
| EnemyAlphaA[MUN] | 14332 | Trainee, red enemy | 1792347626924 | 19 |
| EnemyB[MUN] | 11930 | Eighth-Class Soldier, red enemy | 1792347698264 | 17 |

**Faction:** after the name in the `45 36` body (`A` = end of the name) come `pcId u32, race u8, gender u8`.
Examples: EnemyAlphaA `0b 00 00 00 02 01`, EnemyB `1b 00 00 00 02 01`.
`race=2` fits both enemies identified as Asmodians. Own Elyos: pcId 18 and race 1 in the `33 36` layout.
Additional check for the pcIds 5–36 observed here: `race = ((pcId-5)%4)/2+1`, `gender = ((pcId-5)%2)+1`.
No contradiction in the 194 player packets of the two new captures. On a conflict or an unknown pcId:
faction **unknown**, do not guess. The server band heuristic is not needed. `[MUN]` is the short server name
Munin (Global-EU list: 2313), not part of the transmitted character name.

**Rank field, conservative at first, for one observed end structure:**
`8×00, [control byte 0..3], 21 f4 cb 1f, u32 unknown, u32 rank code, u32 unknown, 5–6×00`.
The anchor (`u32 533460001`) is 21 or 22 bytes before the end of the body; it may occur only once after the name
prefix. The whole variable body before it is explicitly **not** decoded.
First Trainee body: 1484 bytes, anchor at 1463, code at 1471 (`13 00 00 00`).
First EnemyB body: 1516 bytes, anchor at 1495, code at 1503 (`11 00 00 00`);
second body 1532 bytes, anchor at 1511. Do not use fixed offsets from the start of the body.
Trainee code 19 stays the same in four more info records of the second capture; EnemyB code 17 in both records.
Other end variants (`24 f4 cb 1f`, `26 f4 cb 1f`) remain unknown for now.

**User approval as an ASSUMPTION:** code 19 is the lowest rank; smaller codes are higher ranks.
From this: 18 Ninth-Class Soldier, 17 Eighth-Class Soldier, …, 10 First-Class Soldier.
Only 19 and 17 are backed by screenshots. Other names get `*`; codes 1–9 are shown without invented officer titles
as "PvP rank N *". This is not a fully verified rank table.

**Movement/life cycle:** only entities already identified as players are updated via `1a 37`, `1b 37`, `1c 37`,
`29 37` and the existing buff/cast target positions; this movement must never replace our own position.
No spawn position is guessed from unknown masks. `47 36` removes contacts (EnemyAlphaA at
1792347632885: `fc 6f 01 00`); `04 8d` names EnemyB as the victim at 1792347719590.
Map changes and teleports clear moving contacts, even within the same map. Positions older than 10 s are marked as
old and disappear as a live radar dot; contacts without data expire after 120 s.
An old own position or an active ring fix also makes relative distances/directions uncertain;
`DistanceEstimated` marks these cases, shown with `~`/`≈`. In the EnemyB replay, our own real position was
14.5 s old and a ring fix was active: the reported approx. 111 m is an estimate, not a precise measurement.

Implementation: `Protocol/PlayerMessages.cs`, `Radar/RadarEngine.Players.cs`, `Radar/PvpRanks.cs`.
28 minimised test cases derived from real bodies are in `fixtures/players/2026-10-18_abyss.json`.
Name lengths, position data and rank end structures are kept; names are pseudonymised, and the private
profile/equipment area, which is not needed, is replaced with zeros. Kill records keep only the victim ID/u32, no
killer names. The extraction can be reproduced with
`python tools/make_player_fixture.py --names captures/player_fixture_names.private.json`
(existing output files are not overwritten). Raw data, name mapping and screenshots stay local.
CLI: `radar --faction Elyos` stores your own faction; alternatively ⚙ or "Ich spiele" ("I play") in the web view.
"Auto" needs a `33 36` of our own; when starting in the middle of a session, choose manually if needed.

### O8. Additional rank evidence and end variant `26 f4 cb 1f` (2026-10-18, after 0.9.0)

State of this analysis: code 14 was still derived at this point; for later evidence see O9.

Source: running local capture `%LOCALAPPDATA%/CubeRadar/captures/radar_20261018_214745/raw.pcapng`.
For the analysis, a copy was read only up to the last complete pcapng block; the recording was neither stopped
nor changed. C# offline decoder: 73,469 frames, 432 `45 36`, two streams, no resyncs/broken bundles,
one TCP gap. All player packets relevant here are in LZ4 bundles; so their times were taken from the C# dump,
not from guessed top-level offsets of the Python decoder.

Names in this table are again pseudonyms of the same length; the private mapping is only in
`captures/rank_variant_names.private.json` (ignored). Screenshots stay local.

| Pseudonym | Player info (local time) | Screenshot | Shown in game | End variant / code |
|---|---|---|---|---|
| EnemyC | 21:55:01.783 | `AION2_ihPVwNgju2.png`, 21:55:05.255 | Sixth-Class Soldier | `26 f4 cb 1f` / 15 |
| EnemyC, again | 21:55:32.788 | `AION2_c7y9vfLUmr.png`, 21:55:42.436 | Sixth-Class Soldier | `26 f4 cb 1f` / 15 |
| EnemyEcho | 21:55:45.240 | `AION2_7aYFuSdxDY.png`, 21:55:49.823 | Sixth-Class Soldier | `21 f4 cb 1f` / 15 |
| FoeAA | 21:57:14.341 | `AION2_mvg82T0HpX.png`, 21:57:16.926 | Seventh-Class Soldier | `21 f4 cb 1f` / 16 |
| EnemyF | 21:52:42.932 | `AION2_dEyS9R3nWF.png`, 21:52:49.829 | Trainee | `21 f4 cb 1f` / 19 |

So **15 = Sixth-Class Soldier** fits independently in both end variants, and **16 = Seventh-Class Soldier**.
This supports the order assumed so far; still, only the four codes seen, 19/17/16/15, are fully verified, not a
complete rank table. Code 14 stays "Fifth-Class Soldier *" for now.

For EnemyC there are three records with the same rank value: a 22-byte end structure with final byte `01` at
21:55:01.783, 21 bytes with final byte `00` at 21:55:12.785, and again 22 bytes/`01` at 21:55:32.788.
The rank is at **anchor + 8** each time. So the final `01` is now also allowed, but only for the observed 22-byte
structure of variant `26 ...`; the bytes from anchor + 16 up to the final byte must still be zero.
Other non-zero final values, lengths that do not fit, and ambiguous anchors stay invalid.

The fix extends the rank parser only to the exactly observed anchors `21 f4 cb 1f` and `26 f4 cb 1f`.
The variant `24 f4 cb 1f` (EnemyFutureA, no rank recorded) deliberately stays unknown; the tag family as a whole is
not unlocked. Faction, name and ID checks stay unchanged.
The earlier unknown contact EnemyG uses `26 ...`, code 14; EnemyH also `26 ...`, code 15.
For these individual players there is no rank comparison in game; the field interpretation follows the variant
observed now.

36 minimised, pseudonymised test cases with the private profile areas as zero padding are in
`fixtures/players/2026-10-18_rank_variants.json`. The new identity names are not recognised by hard-coding:
only structure/anchor, rank value and faction are checked. `tools/make_player_fixture.py --frames <JSONL> --names <private-mapping> --out <fixture>`
now also supports any offline dump; absolute private source/screenshot paths are not exported.

### O9. Fifth-Class / code 14 and anchor change for the same player (2026-10-18)

More screenshots from the same running recording, again with pseudonyms of the same length:

| Pseudonym | Player info (local time) | Screenshot (local time) | Shown / code |
|---|---|---|---|
| EnemyJ | 22:08:26.505 | `AION2_uu1wFiW0iv.png`, 22:08:30.477 | Fifth-Class Soldier / 14 |
| FoeBB | 22:07:05.603 | `AION2_g7p80hziCm.png`, 22:07:15.079 | Seventh-Class Soldier / 16 |
| FoeBB, same contact | same info | `AION2_06jlxSlAud.png`, 22:07:19.407 | Seventh-Class Soldier / 16 |
| EnemyKKK | 22:07:05.150 | `AION2_sB0omBE31Z.png`, 22:07:10.382 | Seventh-Class Soldier / 16 |

EnemyJ (entity 2062) comes with `21 f4 cb 1f` at 22:08:11.502 and 22:08:26.505, later with `26 f4 cb 1f` at
22:16:26.518, 22:17:49.516 and 22:18:59.521. The complete rank end block after the first tag byte stays the same
in all five records: code 14 at anchor + 8. So an anchor change for the same player is now confirmed as well, not
just the comparison of different players with the same rank.

**14 = Fifth-Class Soldier** is thus also backed by a screenshot and no longer gets the assumption asterisk.
The latest examples confirm **16 = Seventh-Class Soldier** again. The variant `24 ...` has still not been
matched against a rank visible in game and stays unknown.

User approval: the complete descending mapping from Trainee to First-Class may be used:

| Code | Name | Evidence |
|---:|---|---|
| 19 | Trainee | screenshot |
| 18 | Ninth-Class Soldier | derived (`*`) |
| 17 | Eighth-Class Soldier | screenshot |
| 16 | Seventh-Class Soldier | screenshot |
| 15 | Sixth-Class Soldier | screenshot |
| 14 | Fifth-Class Soldier | screenshot |
| 13 | Fourth-Class Soldier | derived (`*`) |
| 12 | Third-Class Soldier | derived (`*`) |
| 11 | Second-Class Soldier | derived (`*`) |
| 10 | First-Class Soldier | derived (`*`) |

The name mapping requires a code that was read successfully; it must not turn an unknown packet structure into a
guessed rank. All ten name mappings and their separate evidence flags have regression tests.
19 more minimised test cases are in `fixtures/players/2026-10-18_fifth_rank.json`; the original names/mapping stay
local under `captures/fifth_rank_names.private.json`. Among them are five info records of the same Fifth-Class
player with both end variants, and two Seventh-Class controls.
Local check of this state: build without warnings/errors, 200 C#, 22 Python and 7 web UI tests passed.

### O10. Class mark directly in the enemy symbol (0.9.1)

User request: soldier class 1–9 directly in the diamond, T for Trainee, ? for unknown. `PvpRanks.Symbol` maps
codes 10–18 to 1–9 and code 19 to T. Other codes, including future officer codes 1–9, are **not** mistaken for
soldier classes. `PlayerView.RankSymbol` is passed to the web view as `rankSymbol`.
The web view has an identical fallback for older snapshots.

Overlay and web radar draw slightly larger red diamonds with a centred dark character. Symbols are drawn after
the name labels (nearest contact on top), so that names do not cover the class digits.
The name/distance label stays next to it; ranks written out in full and assumption asterisks stay in the list.
When the name label is suppressed for enemies standing close together, the class mark is not suppressed.

Replay previews were made without changing the running recording: Trainee symbol T from the first
Abyss capture and symbols 4/5/6 from the later recording. The API returned the matching T and 5,
and the images were checked for readability. Previews and original names stay local and are not published.
State of 0.9.1: build without warnings/errors, 217 C#, 22 Python and 10 web UI tests passed (249 in total).

## Minimap: camera view direction (screen, not network)

The view direction is not in the traffic we read: the server does not send our own movement back (P1), and
client→server is encrypted. For arrow mode it is therefore read from the minimap, from pixels only.

### M1. View cone on the minimap (CONFIRMED, 2026-11-07, 1 screenshot + 167 images at 0.5 s)
Source: a full-screen screenshot (Illicit Trade Spot) and a 90 s recording of only the minimap area (Tolbas Forest,
Shugo Station, Ellun River, with menus and loading screens in between). 2560×1440, borderless full screen
(`FullscreenMode=1`), default UI.

- The minimap is **north-up** (user's statement). The player is in its centre, at 2560×1440 at
  **(2365, 243)**, visible radius ≈ 110 px. Relative to the window height that is 0.135 h from the right edge,
  0.169 h from the top, radius 0.076 h (`MinimapHeading.Default*`).
- The **view cone** is a faintly brightened wedge. Its **two edges are bright radial lines** (luma 120–180,
  map next to them 15–70). Opening angle in all 80 reliably detected images: **108–114°**.
- The **white player arrow** is something else: it shows which way the character faces. In image 112 it pointed
  north-west, while the cone pointed south-south-west (camera turned, character standing still). For an arrow on
  the screen, the camera is what counts, so the cone.
- Detection (`ViewConeDetector`): per degree the line strength (ray minus the mean of two parallel rays ±4 px), the
  35th percentile over 45–95 % of the radius, then the strongest pair of edges 100–122° apart. The angle bisector
  is the view direction.
- Separation: real cones reach 11–77; images without a minimap (skill window, inventory, loading screen) reach at
  most 8.4 or fail on the opening angle. So the threshold is **12**.
- Robustness: a 4 px offset of the centre costs ~1° on average (max. 3°), a radius off by ±10 % < 1°.
- Cost: grabbing the area via GDI ~6 ms (max. 17 ms), detection ~3 ms. The radar reads at ~12 Hz in its own
  thread; the arrow is drawn and smoothed at ~30 Hz.
- Checked live (replay `20261013_114345` at 200 s, arrow over the game): cone detected in Aullaeu Village
  (101°, strength 28), arrow window centred at 40 % height above the character.
- Field test 1 (2026-11-07, 26 min, logger next to the release radar): north −Y confirmed (91 % of walking segments
  within ±35° of the camera, median 2°), arrow off by a median of 10° when running towards a cube, cone detected in
  87 % of game images, longer dropouts only on loading screens.
- Field test 2 (2026-11-07, ~2½ h, 4 cubes, 2 opened ourselves, arrow 2–13° off): cone detected in only 77 %, in
  **Verteron (map 1010) only 63 %**, in smaller areas 89–97 %. Saved crops of the dropouts show: the cone is found
  in the right direction and with a matching width, only its edges are faint on the bright, yellow terrain
  (strength 4–12). Of 104 dropouts in game, 99 had the matching width, 76 a strength ≥ 4.
  Images with an open mouse pointer (menus) were almost all below 2.
- Hence `ViewConeTracker`: weak cones (strength ≥ 4, matching width) count if they are at most 30° off the last
  accepted direction and that direction is at most 1.5 s old. Without a running track, 4 weak cones with
  strength ≥ 9 within 1 s that are at most 6° apart start a new track. On the 167-image recording (with menus
  and loading screens) the rule accepts only 3 extra weak images, all consistent with the neighbouring images, and
  none without a minimap. Live (8.5 min of play, almost only Verteron, logger with the same rule): detected
  84 % → **92 %**, walking direction vs. camera within ±35° in 96 % of 55 segments (median 2.8°). With a steady
  camera, weak measurements are off by a median of 3.6° (max. 7°) from the reliable ones around them.
- Open: other UI sizes and aspect ratios are untested ("Find minimap" finds the position by itself); whether the
  radar's "north" matches the minimap shows on the arrow (if it is off by 90°/180°, change north).

## COMMUNITY / HYPOTHESIS (as of 2026-10-13, sources below)

| Opcode | Meaning | Layout | Source | Status |
|---|---|---|---|---|
| `34 36` | object spawn; Hidden Cube Verteron = template 1200039, Altgard according to Cube Watch = 1301199 (`0x0013DACF`) | id varint, kind u16, template u32, x y z f32, f32, heading f32, 3 B, created u64, … | Cube Watch; own captures | **CONFIRMED** for Verteron (B5); 1301199 HYPOTHESIS |
| `35 36` | object removed: `04` destroyed/opened, `01` out of view | id varint, reason u8 | Cube Watch; own captures | `04` **CONFIRMED** for cubes (B6), `01` observed for other objects |
| `38 36` / `3a 36` | opening starts / is done | object varint, actor varint, `01` / count u32, item u32 | Cube Watch; own captures | **CONFIRMED** (B6) |
| `1e 56` | loot from an opened object | `01`, object u32, object xyz, drop xyz, …, item u32, count u32, … | Cube Watch; own captures | observed (B6) |
| `2a 38` / `2b 38` | buff records with caster position (layouts see P2) | | Cube Watch; NOIA2/Kuroukihime call it buff | **CONFIRMED** (B7, P2) |
| `1a 37` | entity position: id, 2 B, x y z | | HamMeter `main`, Cube Watch | observed for **other** entities, never our own (P1) |
| `1b 37` / `1c 37` / `29 37` | movement: id, flags u8 (+1 B if odd), x y z (… `29 37`: + vx vy vz) | | HamMeter `main`; own captures | observed for **other** entities, never our own (P1) |
| `02 38` kind 2 | cast with heading + xyz | | TheLoop ("caster xyz") | **CONFIRMED: xyz = target**, not caster (P2) |
| `21 36` | map load: count u32, map u32 (+ instance, 0, x y z heading according to TheLoop's encoder) | | cyberbadger, chen-zilei, TheLoop | COMMUNITY |
| `41 36` | NPC spawn, kind `0c/0d` NPC, `04/05` "other objects", `1c/1d/1f/5d/5f` summons | | all meters; kinds according to the HamMeter docs | layout observed (O4) |
| `42 36` | death/removed: id, 0, flag (1 loaded dead/removed, 3 died in combat, 7 out of the world) | | cyberbadger, HamMeter docs | COMMUNITY |

**View range (interest radius):** Cube Watch gives "about 15,000 units". Our measurement (B8) gives ≈ 9,700–10,500
in the plane.

**Map axes (Cube Watch):** north = world −Y, east = world +X. Also a HYPOTHESIS.

**Game mechanics according to research:**
- Numbers from metabot.gg (by their own account from the Global client tables, build 0.0.4387.0): 206 cube groups
  with 3,722 possible spots.
  - Verteron: 95 groups, 1,440 spots
  - Altgard: 59 groups, 1,371 spots
  - Eltnen: 26 groups, 456 spots
  - Morheim: 26 groups, 455 spots
- At most one cube per group is active at a time (th.gl). An opened cube respawns, without a fixed timer.
  The KR patch of 2026-01-14 introduced a spawn delay.
- Keys are consumed when opening. Cubes do not appear on the minimap. There is a shimmer sound.
- Many spots are under water.

## Core questions: status

| # | Question | State | Next step |
|---|---|---|---|
| 1 | Do cubes come as an entity? | **Yes, CONFIRMED (Verteron):** `34 36`, templates 1200039, 1200040, 1200041 and since 2026-12-02 1201756 at new spots (B5, B9, B14). Templates differ per zone and variant. | collect Altgard/Eltnen/Morheim templates |
| 2 | Send radius | **≈ 9,700–10,500 units planar (≈ 100 m), 4 measurements (B8)** | more sightings; exit radius (F7 test) |
| 3 | Despawn/opened | **CONFIRMED (2×):** `38 36` → `3a 36` (+4.25 s) → `35 36` reason `04` (B6) | check reason `01` for cubes (out of view); openings by others |
| 4 | Own position | **CONFIRMED (phase 2):** `2a 38`, `2b 38`, `02 38` (we as target), `0e 38`, only tied to events. Fallback ring fix (P1–P6) | check `21 36`/`23 36` on zone change; test position ping |
| 5 | Zone-wide hint | nothing found (research) | check along the way in phase 1 |

**Abort criterion:** does **not** apply. Cubes come over the wire from ≈ 100 m away (B8), far beyond the
interaction range (≈ 2 m, B7).

## Sources

- Reference repos in `ref/` (read only, commit state of 2026-10-13):
  - cyberbadger6969/aion2-dps-meter `414de5c`: basis of our decoder, GPL-3.0
  - chen-zilei/aion2-meter `6123e44`
  - TheLoop705/aion2dps `97cc198`: the only repo with real spawn fixtures incl. xyz
  - domel1998/Aion2DPSMeter `20ba3c3`: `opcodes.json`
  - ZDYoung0519/NOIA2 `00fa903`; rrew22802-del/aion2-dps `d9f1d98` (fork of NOIA2)
  - Kuroukihime/AIon2-Dps-Meter `42b0ce1`
  - NennMichSchinken/HamMeter-Aion2 `bda574d`: `main` is newer than PR #1 and documents `1a 37`/`1b 37`, `1c 92` and the spawn kinds
  - **ayi-afk/aion2cubedetector ("Cube Watch") `a699221`**: passive cube detector in V. **No licence**, so we
    take no code from it, only protocol facts as hypotheses. Test vectors in `proto/proto_test.v`.
- Spot data: th.gl node files, decoded during research into `data/external/hidden_cube_spots_thgl.csv`.
  - 3,722 spots, axes already in packet order.
  - Licence unclear, so not in Git.
  - A Cube Watch vector (−70398.0 / −93147.4) hits the th.gl spot `hidden_cube@-93147:-70398` exactly.
- Mechanics: metabot.gg/en/aion-2/hidden-cubes; aion2.th.gl/guides/Hidden Cube; Destructoid (2026-10-06); games.gg
  (2026-10-07); KR patch notes of 2026-01-14 (via ruliweb).
- ToS: The Completionist (Kloggzer) removed the radar and live cubes in v2.0.0 (2026-10-08). The reason given by the
  author: NCSOFT support called software that intercepts or analyses game data a ToS violation. This is the
  author's statement, not an NCSOFT publication.

## Changelog

- **2026-10-13 (phase 0):** setup, research, `cuberadar dump` (live/pcapng), independent Python decoder, first
  live recording `20261013_112703`. Confirmed findings B1–B4, observations O1–O5, fixtures
  `2026-10-13_bundle_objects` and `2026-10-13_spawns`.
- **2026-10-13 (phase 1, first recording):** `20261013_114345` in Verteron, 2 cubes opened.
  - Confirmed findings B5–B8: cube template 1200039, opening and removal, own position `2a 38`, radius ≈ 10,500.
  - New: `config/cubes.json`, `ObjectMessages` (C#), fixture `fixtures/cubes/2026-10-13_verteron_two_cubes.json`,
    `tools/objects.py`, `tools/radius.py`.
  - The only marker in this recording was `cube_opened` (F6) at 11:47:10.8, not F5. It was not needed for the
    analysis.
- **2026-10-13 (phase 1 completed):** accepted, as requested, without another recording.
  - Open and postponed: cube exit `35 36` reason `01`, more radius measurements, templates of other zones. The
    radar collects this data while it runs.
- **2026-10-13 (phase 2):** own position from 4 sources (P1–P6), `PositionMessages` (C#) and fixture `selfpos`.
  - `02 38` kind 2 carries the target position. This corrects TheLoop's reading.
  - Ring fix fallback. New tools: `selfscan.py`, `selftrack.py`, `ringfix.py`.
- **2026-10-13 (phase 3, built):** `cuberadar radar` with `RadarEngine`, SQLite spot DB, web UI on
  127.0.0.1:5313 (radar, map, list, WebSocket) and self-check from `config/radar.json`.
  - Template learning via key item and spot match.
  - A cube that is not sent again although you are close to it counts as "gone".
  - Tested by replay of `20261013_114345` (both cubes, status up to "opened by you") and 20 s live.
  - The acceptance test in game is still pending. The north axis (−Y according to Cube Watch) is also still open.
- **2026-10-13 (phase 3 accepted):** feedback: "every cube was detected well and gave me a warning".
  Session `radar_20261013_122710`: 3 cubes, one opened by player 9019 and two by you.
  - New: B9 (template 1200041), B10 (`created` = spawn), B11, P7 (own position from `21 36`/`23 36`, map 1010).
  - Radar: height display (▲/■/▼, height bar, "above/below you"), track break on teleports, rest period for
    radius samples. The first map load only clears cubes of another zone.
- **2026-10-13 (Radar 0.4.0):** overlay over the game. It is a small click-through window, always on top, and never
  takes the focus (Ctrl+Shift+F10 on/off, F11 move).
  - The north direction is now kept on the server side (`POST /api/north`, `data/settings.json`) and applies to the
    web UI and the overlay alike.
  - B12 added: missed cubes had not gone undetected, other players opened them after 18–20 s.
- **2026-10-13 (Radar 0.4.1):** the overlay is now a mini radar.
  - North up, you in the centre, rings, view range, your walking track.
  - Cubes as ▲/▼/■ with distance and height; outside the zoom a » pointer at the edge.
  - Zoom 60 / 120 / 250 m (Ctrl+Shift+F12), stored in `data/settings.json`.
- **2026-10-13 (Radar 0.4.2):** overlay behaviour like other game overlays.
  - Can always be moved with the mouse (no more unlocking with F11), zoom with the mouse wheel.
  - Only visible while Aion 2 is the foreground window.
  - Hidden while the mouse pointer is visible (heuristic for menus/UI mode, can be switched off with
    `OverlayHideInMenus`). If the pointer is over the overlay, it stays visible so you can grab it.
  - For this, only the Windows window and cursor state is read. Whether the game really hides the cursor in the
    world has to be seen while playing.
- **2026-10-13 (Radar 0.5.0):** overlay-only mode (`radar --overlay-only`, `overlay.cmd`, in the package
  "Nur Overlay starten.cmd", German for "start overlay only").
  - No browser, the console is hidden, output goes to `radar.log`.
  - Tray icon with overlay on/off, zoom, web view and quit. The tray icon is also there in normal mode.
- **2026-10-13 (Radar 0.6.0):** settings window, reachable via the ⚙ button in the overlay and via the tray icon.
  - Sound (on/off, test, own .wav), zoom, size, opacity, north, visibility rules, reset position,
    web view, quit.
  - Changes are applied and saved immediately.
  - While our own settings window is in front, the overlay stays visible.
- **2026-10-13 (Radar 0.7.0):** single file `Cube Radar.exe`.
  - Windows app without a console, self-contained and compressed.
  - The web UI and the default configuration are embedded and are unpacked to
    `%LOCALAPPDATA%\CubeRadar\app\<version>`; data is in `%LOCALAPPDATA%\CubeRadar`.
  - A double-click starts the overlay.
  - Errors (Npcap missing, already running, crash) appear as message boxes.
  - Own program icon; new menu item "Open recordings folder".
  - Addendum: the exe from `dist\` in the project folder did not find the web UI (crash at start); fixed.
- **2026-10-13 (Radar 0.7.1):** volume slider for the cube sound (5–100 %, default 80 %).
  - While you move the slider, the sound plays at the new volume as soon as the slider rests for a moment.
  - The beep (1200 Hz + 1600 Hz as before) is now generated by the radar and played from memory with `PlaySound`;
    `Console.Beep` had no volume.
  - An own .wav is made quieter before it plays (PCM 8/16/24/32 bit and 32-bit float). Compressed .wav files
    play at their original volume; if the file is not a WAV, the beep plays instead.
- **2026-10-13 (Radar 0.7.2):** from the start, the radar is listed as its own app "Cube Radar" in the Windows volume
  mixer.
  - Reason: a tester has the system sounds muted and wants to control the radar separately. The running 0.7.1
    radar was missing from the mixer and had no audio session when measured. With `PlaySound` the session only
    appears with the first sound; after that, it stayed for at least 400 s in the test.
  - Measured with the Core Audio session list: 0.7.1 already played in its own session, not under
    system sounds.
  - Now a waveOut device keeps the session open from the start. It is only active during a sound, otherwise
    inactive (measured), so it keeps nothing awake.
- **2026-11-07 (Radar 0.10.0):** green arrow above the character, pointing to the nearest cube.
  - Display can be chosen: mini radar, arrow or both (⚙ → Overlay → Display, tray → Display).
  - The camera view direction comes from the view cone of the minimap (M1, `ViewConeDetector`, `MinimapHeading`),
    from pixels only; "Find minimap" finds the position for other UI sizes.
  - Arrow as a 3D slab in perspective (front = into the screen), distance and height below it, faded when the
    position is old or estimated, "?" without a detected minimap, a "here" ring under 4 m. Click-through, can only
    be moved while the settings are open.
  - New: `cuberadar minimap` (check detection on screenshots, `--find`, `--arrow-png`), 10 synthetic tests.
- **2026-11-07 (Radar 0.10.1):** arrow mode also detects the minimap on bright terrain.
  - `ViewConeTracker` accepts faint view cones if they continue from the last direction or if several images
    agree (M1, field test 2). Verteron in the live comparison: 84 % → 92 % detected, 8 new tests.
- **2026-11-28 (Radar 0.11.0):** hide cubes that cannot be collected (tester request).
  - By hand: `Ctrl+Shift+Del` (the cube the arrow points to; `RadarSnapshot.Target`), a click on the cube in the
    mini radar, "hide" in the web view (`POST /api/cubes/{id}/hide`). A hidden cube stays gone as long as it exists
    (identified by object ID + `created`), even after it is sent again, and no longer beeps.
    Show it again via the tray, ⚙ or the web view (`POST /api/cubes/unhide`).
  - Automatically: cubes without an update disappear after 10 min (⚙: never/5/10/20/30), reasons in B13. If such a
    cube comes into view again, it appears again. 5 new tests.
  - Recordings: the exe deletes `captures\radar_*` sessions whose newest file is older than 7 days
    (`CaptureRetention`, ⚙ → Other: 3/7/14/30 days/never), at start and every 6 h. Not in the repository, where the
    captures are evidence. Reason: 35 sessions = 6 GB in 6 weeks. 3 new tests.
- **2026-12-02 (Radar 0.11.1):** the new cube type 1201756 and the 1200040, which had been seen for a while, are now
  built in (B14). Before, the radar only showed them after someone within view range had opened such a cube.
  - Source: tester session of 2026-12-02 (7 h), own session `radar_20261202_144808`, own `radar.db`.
  - New fixture `2026-12-02_verteron_1201756_new_spots.json` (3 real cube sequences), 2 new tests.
