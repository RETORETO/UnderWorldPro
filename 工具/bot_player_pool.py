"""Player-only roster. One cycle crosses seats and initiative for every directed pair."""
from pathlib import Path
import json

ROOT = Path(__file__).resolve().parent
BUILTINS = ("white-anglican", "green-black-renown", "yellow-white-spells")
EXAMPLES = {"blue-black-throne": "blue-black-throne-street-lane",
            "red-black-modern": "bell-keeper-v1", "bell-mages": "bell-mages-v2",
            "radio-luoteren": "radio-v2", "revival": "revival-v2"}
SUBJECTS = (*BUILTINS, *EXAMPLES)
OPPONENTS = SUBJECTS


def profiles():
    release = json.loads((ROOT.parent / "Cards/bot_release.json").read_text(encoding="utf-8-sig"))
    pinned = {p["Id"]: p.get("StrategyVersion", "baseline") for p in release["Data"]["Profiles"]
              if p["Difficulty"] == "Medium"}
    result = {d: dict(Id=d, Difficulty="Medium", StrategyVersion=pinned[d])
              for d in BUILTINS}
    for deck, version in EXAMPLES.items():
        spec = json.loads((ROOT / f"bot-{version}-example.json").read_text(encoding="utf-8-sig"))
        seat, = [s for s in spec["Seats"] if s["Id"] == deck]
        if seat["StrategyVersion"] != version or seat["Difficulty"] != "Medium":
            raise ValueError(f"Unexpected profile: {deck}")
        path = ROOT.parent / seat["DeckPath"].removeprefix("res://")
        data = json.loads(path.read_text(encoding="utf-8-sig"))
        if sum(row["copies"] for row in data["cards"]) != 50:
            raise ValueError(f"Deck size changed: {deck}")
        result[deck] = seat
    return result


def schedule(count, seed, *, evaluation=False, start=0, frozen=None):
    roster = profiles() if frozen is None else frozen
    size = len(SUBJECTS)
    for index in range(start, start + count):
        # Each round visits all subjects and all opponents once. Four cycles cross
        # both seats with both starting players for each of the 56 directed pairs.
        turn, pos = divmod(index, size)
        subject = SUBJECTS[pos]
        opponent = SUBJECTS[(pos + 1 + turn % (size - 1)) % size]
        seat = 1 + (turn + pos) % 2
        first = 1 + (turn // 2 + pos // 2) % 2
        seats = [roster[subject].copy(), roster[opponent].copy()]
        if seat == 2:
            seats.reverse()
        yield seat, dict(Seed=seed + index, Purpose="evaluation" if evaluation else "training",
                         FirstPlayer=first, Full=True, Seats=seats)

