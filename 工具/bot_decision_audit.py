"""离线单席诊断。使用当前 .tres 印刷值，调用方负责校验批次版本及公平终局。
Offered 是机会记录，Selected 是正面打出/现身决定，均不证明结算。
Retained 只看 EndPassTurn 正面角色及附属。白眼是先手调查。
"""
from collections import Counter, defaultdict
from functools import lru_cache
from pathlib import Path
import re


@lru_cache(None)
def labels(code):
    if not code or not re.fullmatch(r"[A-Z]+[0-9]+", code):
        return ()
    folder = Path(__file__).resolve().parents[1] / "Cards/Data/PlayerCards" / code.rstrip("0123456789")
    path = next(folder.glob(code + "_*.tres"), None)
    if not path:
        return ()
    stats = dict(re.findall(r"^(Investigation|FirstStrikeInvestigation|CategoryFlag) = (\d+)",
                            path.read_text(encoding="utf-8-sig"), re.M))
    tags = []
    if code == "JZ040":
        tags.append("Skull")
    elif stats.get("CategoryFlag") not in ("1", "4"):
        return ()
    if int(stats.get("Investigation", 0)):
        tags.append("Eye")
    if int(stats.get("FirstStrikeInvestigation", 0)):
        tags.append("WhiteEye")
    return tuple(tags)


def analyze(match, seat):
    if seat not in (1, 2):
        raise ValueError("seat must be 1 or 2")
    metrics, assets, events = {}, Counter(), []
    opening = None
    single_discount_target = None
    names = defaultdict(set)
    same = set()
    tags = ("Eye", "WhiteEye", "Skull")
    special = {"JC045": "Priest", "JC052": "Skuld", "JZ040": "Skull", "JC094": "Voodoo", "JC085": "Zombie"}
    face = ("PlayCard", "RevealCovert")

    def flags(prefix, suffix, codes):
        for tag in tags:
            metrics[prefix + tag + suffix] = int(any(tag in labels(c) for c in codes))

    for row in match.get("ScoreTraces") or []:
        if row["Seat"] == seat and row.get("TemplateUid") and row.get("SourceUid"):
            names[row["SourceUid"]].add(row["TemplateUid"].split("_")[0])
    for sample in match.get("PhaseSamples") or []:
        p = next((x for x in sample["Players"] if x["Player"] == seat), None)
        if not p:
            continue
        turn, phase = sample["Turn"], sample["Phase"]
        if turn == 1 and phase == "StartReset" and opening is None and p.get("Hand") is not None:
            opening = list(p["Hand"])
            flags("Opening", "", opening)
        if p.get("Field") is None:
            continue
        visible = [c for c in p["Field"] if c.get("Hidden") is False]
        for card in visible:
            names[card["Uid"]].add(card["Code"])
        # 只标出值得复查的资源组合，不将持有组件当作可打出的证明。
        if turn == 2 and phase == "ActionFirst" and sample.get("ObservedAt") == "PhaseEntry":
            if any(c["Code"] == "JC042" for c in visible):
                targets = sorted(c for c in (p.get("Hand") or []) if c in {"JC044", "JC045", "JZ040"})
                if targets:
                    metrics["T2DiscountPieces"] = 1
                    single_discount_target = targets[0] if len(targets) == 1 else None
                    events.append(dict(Turn=turn, Phase=phase, Kind="DiscountPieces", Cards=targets))
        if turn in (1, 2) and phase == "EndPassTurn":
            flags(f"T{turn}", "Retained", [c["Code"] for c in visible])
        metrics.setdefault("SameAreaObserved", 0)
        areas = defaultdict(set)
        for c in visible:
            if c.get("Area"):
                areas[c["Area"]].add(c["Code"])
        for area, codes in areas.items():
            if {"JC094", "JC085"} <= codes and (turn, area) not in same:
                same.add((turn, area))
                metrics["SameAreaObserved"] = 1
                events.append(dict(Turn=turn, Phase=phase, Kind="SameArea", Area=area))

    def code(uid):
        return next(iter(names[uid])) if len(names[uid]) == 1 else None

    def zombie_cost(materials):
        return any(code(x["Uid"]) == "JC085" for x in (materials or {}).get("Sacrifice", []))

    offers = defaultdict(list)
    for o in match.get("Opportunities") or []:
        if o["Seat"] == seat:
            offers[o["DecisionIndex"]].append(o)
    # 复生行尸需要重新打出才能再次支付，不能要求两次发动在动作表中相邻。
    voodoo = Counter()
    counts = Counter()
    for i, d in enumerate(match.get("ActionDecisions") or []):
        if d["Seat"] != seat:
            continue
        turn, kind = d["Turn"], d["SelectedKind"]
        args = d.get("SelectedArguments") or []
        uid = args[0] if args else None
        card = code(uid)
        if turn in (1, 2):
            for suffix in ("Selected", "Offered"):
                if suffix == "Offered" and match.get("Opportunities") is None:
                    continue
                for tag in tags:
                    metrics.setdefault(f"T{turn}{tag}{suffix}", 0)
            if kind in face:
                for tag in labels(card):
                    metrics[f"T{turn}{tag}Selected"] = 1
        for o in offers[i]:
            a = o.get("Args") or []
            if o["Kind"] in face and a:
                source = code(a[0])
                if turn in (1, 2):
                    for tag in labels(source):
                        metrics[f"T{turn}{tag}Offered"] = 1
                if source in special:
                    metrics.setdefault(special[source] + "FirstOfferedTurn", turn)
            if o["Kind"] == "ActivateAbility" and len(a) > 1 and (a[1] or "").startswith("JC094_"):
                metrics["VoodooOffered"] = 1
                if zombie_cost(o.get("Materials")):
                    metrics["ComboOffered"] = 1
                    metrics.setdefault("FirstComboIndex", i)
        if kind == "Pass":
            continue
        if kind == "EstablishAsset":
            assets[card or "Unknown"] += 1
            # 牌号重合只用于定位复查，期间可能补到副本或失去信徒。
            if turn == 2 and card and card == single_discount_target:
                metrics["T2DiscountTargetAsset"] = 1
        if kind in face and card in special:
            counts[special[card] + "Played"] += 1
            metrics.setdefault(special[card] + "FirstPlayedTurn", turn)
        effect = args[1] if kind == "ActivateAbility" and len(args) > 1 else ""
        if effect.startswith("JZ040_"):
            counts["SkullActivated"] += 1
        if effect.startswith("JC094_"):
            counts["VoodooActivated"] += 1
            counts["ComboActivated"] += int(zombie_cost(d.get("ActivationMaterials")))
            counts["RepeatActivations"] += int(voodoo[turn, uid] > 0)
            voodoo[turn, uid] += 1
        if card in special or kind == "EstablishAsset" or turn in (1, 2):
            events.append(dict(Turn=turn, Phase=d.get("Phase"), Index=i, Kind=kind, Code=card,
                               Key=d.get("SelectedKey"), Materials=d.get("ActivationMaterials")))
    if match.get("ActionDecisions"):
        for key in [x + "Played" for x in special.values()] + [
                "SkullActivated", "VoodooActivated", "ComboActivated", "RepeatActivations"]:
            metrics[key] = counts[key]
    return dict(Metrics=metrics, Assets=dict(assets), Events=events, Opening=opening)
