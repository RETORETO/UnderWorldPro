"""Import subtitle metadata from the sibling UndergroundBattle project.

Usage: python 工具/import-card-subtitles.py [--source PATH] [--check]
Only SubCardName is changed; card identities, main names and rules are preserved.
"""
import argparse
import hashlib
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
# This project's area sequence predates the source project's expansion prefixes.
AREA_CODES = (
    "DQJC107 DQJC108 DQJC109 DQJC110 DQJC111 DQJC112 DQJC113 DQJC114 "
    "DQJC115 DQJC116 DQXQ01 DQWM001 DQWM002 DQWM003 DQWM004 DQWM005 "
    "DQCQ01 DQCQ02 DQCQ03 DQBQ01 DQBQ02 DQBQ03 DQBQ04 DQBQ05 "
    "DQBQ06 DQBQ07 DQBQ08 DQBQ09 DQBQ10"
).split()


def normalized(code):
    m = re.fullmatch(r"([A-Z]+)([0-9]+)", code)
    if not m:
        raise ValueError(f"Invalid collector code: {code}")
    return m[1] + str(int(m[2]))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=ROOT.parent / "UndergroundBattle-main")
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    paths = ["docs/factions/card-specifications.json", "rust-game/data/cards.json",
             "rust-game/src/society.rs"]
    sources = {p: (args.source / p).read_bytes() for p in paths}
    specs = json.loads(sources[paths[0]])["cards"]
    records = {}
    for code, card in specs.items():
        fields = card.get("fields", {})
        if fields.get("subtitle"):
            records[normalized(code)] = dict(sourceId=code, name=fields["name"],
                                             subtitle=fields["subtitle"], source=paths[0])
    # Executable definitions contain later individual corrections (e.g. JC096).
    overrides = []
    for card in json.loads(sources[paths[1]])["cards"]:
        if not card.get("subtitle"):
            continue
        key = normalized(card["id"])
        if key in records and records[key]["subtitle"] != card["subtitle"]:
            overrides.append(dict(sourceId=card["id"], specification=records[key]["subtitle"],
                                  executable=card["subtitle"]))
        records[key] = dict(sourceId=card["id"], name=card["name"],
                            subtitle=card["subtitle"], source=paths[1])
    # Confirmed executable societies supplement/correct the specification snapshot.
    society_text = sources[paths[2]].decode("utf-8")
    for code, name, subtitle in [("MSJC06", "圣贤", "热爱之道"),
                                 ("MSJC08", "梦境行者", "幻梦呓语"),
                                 ("MSJC09", "秘社", "未知的聚会")]:
        if f'subtitle: "{subtitle}".into()' not in society_text:
            raise ValueError(f"Recheck society source for {code}")
        key = normalized(code)
        if key in records and records[key]["subtitle"] != subtitle:
            overrides.append(dict(sourceId=code, specification=records[key]["subtitle"], executable=subtitle))
        records[key] = dict(sourceId=code, name=name, subtitle=subtitle, source=paths[2])

    imported, used, pending = [], set(), []
    for path in sorted((ROOT / "Cards/Data").rglob("*.tres")):
        original = path.read_bytes()
        text = original.decode("utf-8")
        uid_match = re.search(r'^UID = "([^"]+)"', text, re.M)
        if not uid_match:
            continue
        uid = uid_match[1]
        code = uid.split("_", 1)[0]
        if "AreaCards" in path.parts:
            code = AREA_CODES[int(re.fullmatch(r"DQ([0-9]+)", code)[1]) - 1]
        key = normalized(code)
        record = records.get(key)
        if not record:
            continue
        name = re.search(r'^CardName = "([^"]*)"', text, re.M)[1]
        # Keep original punctuation/spelling; expose differences for review in the manifest.
        imported.append(dict(uid=uid, path=path.relative_to(ROOT).as_posix(),
                             cardName=name, **record))
        used.add(key)
        line = "SubCardName = " + json.dumps(record["subtitle"], ensure_ascii=False)
        if re.search(r"^SubCardName = .*", text, re.M):
            text = re.sub(r"^SubCardName = [^\r\n]*", lambda _: line, text, flags=re.M)
        else:
            newline = "\r\n" if b"\r\n" in original else "\n"
            text = text.replace(uid_match[0], uid_match[0] + newline + line, 1)
        if text.encode("utf-8") != original:
            pending.append(path)
            if not args.check:
                path.write_bytes(text.encode("utf-8"))
    manifest = dict(sourceProject="UndergroundBattle-main", sourceSha256={
        p: hashlib.sha256(data).hexdigest() for p, data in sources.items()},
        policy="Match collector codes, normalize zero padding, explicitly map areas; executable subtitles override specifications. Preserve full printed subtitle and main name.",
        overrides=overrides, imported=imported,
        unmatched=[r for k, r in sorted(records.items()) if k not in used])
    target = ROOT / "Cards/subtitle_import.json"
    output = (json.dumps(manifest, ensure_ascii=False, indent=2) + "\n").encode("utf-8")
    if not target.exists() or target.read_bytes() != output:
        pending.append(target)
        if not args.check:
            target.write_bytes(output)
    print(json.dumps(dict(imported=len(imported), unmatched=len(manifest["unmatched"]),
                          pending=len(pending), check=args.check), ensure_ascii=False))
    if args.check and pending:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
