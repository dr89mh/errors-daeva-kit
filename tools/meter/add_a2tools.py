"""Adds what the game data tables in data/ do not have yet from a newer checkout of taengu/A2Tools-DPS-Meter (GPL-3.0,
game data (c) NCSOFT): NPCs (e.g. the bosses of Ludra Hard), skill names and dungeon names. Existing entries are never
changed, so the counting of fights the meter already knows stays the same.

Run: python -I tools/meter/add_a2tools.py <path to A2Tools-DPS-Meter/src/data> src/Meter/data"""
import json, os, sys

src, out = sys.argv[1], sys.argv[2]


def load(path):
    return json.load(open(path, encoding="utf-8")) if os.path.exists(path) else {}


def save(name, data):
    with open(os.path.join(out, name), "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, separators=(",", ":"), sort_keys=True)


for lang in ("en", "de"):
    npcs = load(os.path.join(out, f"npcs-{lang}.json"))
    new = 0
    for code, v in load(os.path.join(src, "i18n", "npcs", f"{lang}.json")).items():
        if not code.isdigit() or code in npcs or not isinstance(v, dict) or not v.get("name"):
            continue
        e = {"n": v["name"]}
        if v.get("isBoss"): e["b"] = 1
        if v.get("dungeonId"): e["d"] = v["dungeonId"]
        if v.get("isDummy"): e["x"] = 1
        npcs[code] = e
        new += 1
    save(f"npcs-{lang}.json", npcs)
    skills = load(os.path.join(out, f"skills-{lang}.json"))
    added = 0
    for code, name in load(os.path.join(src, "i18n", "skills", f"{lang}.json")).items():
        if code.isdigit() and code not in skills and isinstance(name, str) and name:
            skills[code] = name
            added += 1
    save(f"skills-{lang}.json", skills)
    print(lang, "npcs +", new, "skills +", added)

zones = load(os.path.join(out, "zones-en.json"))
added = 0
for code, v in load(os.path.join(src, "i18n", "dungeons", "en.json")).items():
    name = v if isinstance(v, str) else (v or {}).get("name")
    if code.isdigit() and code not in zones and name:
        zones[code] = name
        added += 1
save("zones-en.json", zones)
print("zones +", added)
