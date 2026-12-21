"""Offline threat estimates. Read one observer's public board, never the opponent's deck."""
from collections import Counter, defaultdict
from functools import lru_cache
from pathlib import Path
import argparse
import gzip
import hashlib
import json
import re

ROOT = Path(__file__).resolve().parents[1]


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def code(card):
    return (card["code"] or "").split("_")[0]


def ordinary(card):
    return ("Character" in card["CategoryFlag"] and card["Cost"] >= 0 and
            not any(re.search(r"(?:^|\s)公开(?:\s|$)", t) for t in card["Effects"]))


def roles(card, first):
    text = "".join(card["Effects"])
    def stat(name):
        return card[name] + (card["FirstStrike"+name] if first else 0)
    tags = []
    if stat("Investigation") or "可视作［黑眼］" in text:
        tags.append("调查")
    if stat("Strength"):
        tags.append("战斗")
    if stat("Power") > 1 or "可视作［黑眼］和［黑星］" in text:
        tags.append("势力增量")
    if re.search(r"进场触发：[^。]*消灭[^。]*本地区[^。]*", text) and any(
            e["Timing"] == "EnterTrigger" and any(a["Verb"] == "Destroy" for a in e["Actions"])
            for e in card["EffectDataList"]) and "所有" in text:
        tags.append("地区清场")
    if "略过本地区的战斗" in text:
        tags.append("跳过战斗")
    if "抓一张牌" in text or "抓牌" in text:
        tags.append("补牌")
    return tags


class ThreatBook:
    def __init__(self):
        templates = load(ROOT/"Cards/card_templates.json")["Templates"]
        self.cards = {c["UID"].split("_")[0]: c for c in templates if c["Kind"] == 0}
        self.library = []
        # Only the published built-ins, never a submitted deck or an experiment profile.
        source = (ROOT/"Script/IO/BotDeckCatalog.cs").read_text(encoding="utf-8-sig")
        default = re.search(r'DefaultBotName = "([^"]+)"', source)[1]
        for name in re.findall(r'new\("[a-z0-9-]+", "([^"]+)"\)', source.replace(", DefaultBotName)", ', "'+default+'")')):
            deck = load(ROOT/"Decks"/(name+".json"))
            members = Counter()
            for c in deck["cards"]:
                members[Path(c["templatePath"]).stem.split("_")[0]] += c["copies"]
            council = Path(deck["councils"][0]["templatePath"]).stem.split("_")[0]
            self.library.append((council, members))
        if not self.library:
            raise ValueError("No published reference decks")
        self.eligible = {k for k,c in self.cards.items() if ordinary(c)}

    @lru_cache(maxsize=512)
    def prior(self, council, shown):
        # Weights are ranking heuristics, not calibrated probabilities. Public
        # council alone must never imply a known list or a particular back.
        counts = Counter(shown)
        scores = Counter()
        for leader, deck in self.library:
            overlap = sum(k in deck for k in counts)
            weight = (3 if leader == council else 1) * (1+overlap)**2 / (1+len(counts)-overlap)
            for k in deck.keys() & self.eligible:
                scores[k] += weight * max(.15, deck[k]-counts[k])
        for k in counts.keys() & self.eligible:
            scores[k] += 1
        return scores

    def forecast(self, frame, area, revealed=()):
        # No instance identifier participates in ranking. Matching loc to the
        # requested area is the only use of a public board identifier here.
        face = [c for c in frame["cards"] if c["flags"][0] in (2,3,4,5,6,8)
                and not any(c["flags"][3:5]) and c["code"]]
        enemy = [c for c in face if c["flags"][2 if c["flags"][0] in (6,8) else 1] == -1]
        council = next((code(c) for c in enemy if c["flags"][0] == 3), "")
        assets = [self.cards[code(c)] for c in enemy if c["flags"][0] == 4 and code(c) in self.cards]
        shown = tuple(sorted(code(c) for c in enemy if code(c) in self.cards))
        prior = self.prior(council, shown)
        colors = Counter(k for a in assets for k in a["Colors"])
        domains = Counter(k for a in assets for k in a["MagicDomains"])
        state = frame["state"]
        first, mana, temporary = state[3] == -1, state[20], state[21]
        bodies = sum(c["flags"][0] == 6 and c["flags"][2] == 1 and c["loc"] == area
                     for c in frame["cards"])
        habits = Counter(revealed)
        ranked = []
        for k, weight in prior.items():
            c = self.cards[k]
            loyal = all(pool[r["Name"]] >= r["Amount"] for pool, field in
                        ((colors, "Color"), (domains, "Domain")) for r in c[field+"LoyaltyRequirements"])
            tags = roles(c, first)
            price = c["Cost"]
            ready = loyal and price <= mana
            if ready:
                window = "本步骤" if price > mana-temporary else "费用足够"
            else:
                window = "暂缺费用或忠诚"
            if c["ExtraCostDescription"] or c["IsExtraCostMandatory"] or "额外费用" in "".join(c["Effects"]):
                window = "额外费用待核"
            score = weight * (1 if loyal else .55) * (1 if ready else .7)
            if bodies >= 2 and "地区清场" in tags:
                score *= 1.5
            ranked.append((score * (1 + .5 * min(2, habits[k])), k, window, tags))
        ranked.sort(key=lambda a: (-a[0], a[1]))
        # The public council and shown cards give plausible threats. Treat
        # spell discounts and special payments as unresolved, not certain.
        # One area at a time. Do not add every possible reveal together.
        threats, conditional, lasting = set(), set(), set()
        plausible = {k for leader, deck in self.library if leader == council for k in deck} | set(shown)
        for _, k, window, tags in ranked:
            if k not in plausible:
                continue
            if window in ("费用足够", "本步骤"):
                threats.update(tags)
                if window == "费用足够":
                    lasting.update(tags)
            else:
                conditional.update(tags)
        # A warning opens an earlier-vs-later comparison; never force a move.
        slot = next((int(c["loc"]) for c in frame["cards"] if c["flags"][0] == -1
                     and c.get("id") == area and str(c["loc"]).isdigit()), None)
        def pending(phase):
            return state[1] < 6 or (state[1] <= 8 and
                    (slot is None or slot > state[2] or slot == state[2] and state[1] < phase))
        comparisons = []
        if "地区清场" in threats and bodies >= 1 and state[1] in (3,4):
            comparisons.append("继续投入或分区保留")
        if "战斗" in threats and bodies and pending(7):
            comparisons.append("花费余费或保留响应")
        if ("调查" in threats or "跳过战斗" in threats) and pending(6):
            comparisons.append("提前现身或等调查前")
        return {"council": council, "unknown": True, "possible": sorted(threats),
                "compare": comparisons, "onlyWithTemporary": sorted(threats - lasting),
                "conditional": sorted(conditional - threats),
                "top": [(k, w, tags) for _,k,w,tags in ranked[:5]]}

def review(book, root):
    results = Counter()
    matches = defaultdict(Counter)
    rows = {r["id"]: r for r in load(root/"result.json")["rows"]}
    for job in load(root/"batch.json")["jobs"]:
        row = rows[job["Id"]]
        if not row["ok"]:
            results["excluded"] += 1
            continue
        data = (root/"stage"/(job["Id"]+".jsonl.gz")).read_bytes()
        if hashlib.sha256(data).hexdigest().upper() != row["traceSha"].upper():
            raise ValueError(job["Id"])
        results["games"] += 1
        pending = {1: {}, 2: {}}
        history = {1: [], 2: []}
        for line in gzip.decompress(data).splitlines():
            frame = json.loads(line)
            current = pending[frame["seat"]]
            public = {c["id"]: c for c in frame["cards"] if c["flags"][0] in (6, 7) and c["flags"][2] == -1}
            for uid in list(current):
                c = public.get(uid)
                if c and c["flags"][0] == 6 and c["flags"][4]:
                    continue
                guesses = current.pop(uid)
                if not c or c["flags"][3] or not c["code"]:
                    continue
                # Score the frozen earlier estimate first. Only subsequent
                # forecasts for this seat can use this now public identity.
                truth = code(c)
                history[frame["seat"]].append(truth)
                naive = Counter()
                for leader, deck in book.library:
                    if leader == guesses["council"]:
                        naive.update({k:v for k,v in deck.items() if k in book.eligible})
                baseline = sorted(naive, key=lambda k: (-naive[k], k))
                for group in (results, matches[guesses["council"]]):
                    group["shown"] += 1
                    group["outside"] += int(not any(leader == guesses["council"] and truth in deck
                                                    for leader, deck in book.library))
                    for n in (1, 3, 5):
                        group["copies"+str(n)] += int(truth in baseline[:n])
                        group["top"+str(n)] += int(truth in [v[0] for v in guesses["top"][:n]])
            if frame["choice"] or frame["state"][4] != 1:
                continue
            for uid,c in public.items():
                if c["flags"][0] == 6 and c["flags"][4] and uid not in current:
                    current[uid] = book.forecast(frame, c["loc"], history[frame["seat"]])
                    results["backs"] += 1
    return dict(totals=results, byCouncil=matches)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("recording", type=Path)
    args = parser.parse_args()
    book = ThreatBook()
    print(json.dumps(review(book, args.recording), ensure_ascii=False, indent=2))

