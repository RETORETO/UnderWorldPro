"""Read-only review of local human demonstrations. No training inputs or network calls."""
import argparse
import csv
import json
import os
from pathlib import Path
from collections import Counter

ROOT = Path(__file__).resolve().parents[1]
CARDS = {c["UID"]: c["CardName"] for c in json.loads(
    (ROOT / "Cards/card_templates.json").read_text("utf-8-sig"))["Templates"]}
KINDS = dict(Pass="让过", PlayCard="打出", MulliganReport="调度", EstablishAsset="资产",
             ActivateAbility="发动", RevealCovert="现身", DeployCovert="暗藏", TapForMana="产费",
             AdvancePlan="推进", Concede="认输")
PHASES = dict(StartReset="重置", StartPrepare="准备", StartDraw="抓牌", ActionFirst="先手行动",
              ActionSecond="后手行动", PreCombat="对抗前", CombatInvestigation="调查",
              CombatStrength="战斗", CombatPower="势力", EndCleanup="清理", EndRecover="恢复",
              EndPassTurn="交接", Mulligan="调度")


def label(uid):
    return CARDS.get(uid, uid or "")


def cells(row):
    # Never interpret custom card or deck text as a spreadsheet formula.
    return ["'" + x if isinstance(x, str) and x.lstrip().startswith(("=", "+", "-", "@")) else x for x in row]


def table(path, head, data):
    with path.open("w", encoding="utf-8-sig", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(head)
        writer.writerows(cells(row) for row in data)


def read(path, test=False):
    records = []
    with path.open("rb") as f:
        for line in f:
            if not line.endswith(b"\n"):  # may still be appending
                break
            records.append(json.loads(line))
    expected = "integration-test" if test else "human-demonstration"
    if not records or records[0].get("purpose") != expected or records[0].get("version") != 1:
        raise ValueError("文件用途或版本不匹配")
    return records


def review(path, out, test=False):
    records = read(path, test)
    header = records[0]
    end = records[-1] if records[-1]["type"] == "end" else {}
    seat = header["seat"]
    frames = {r["frame"]: r["state"] for r in records if r["type"] == "frame"}
    acks = {r["attempt"]: r["ok"] for r in records if r["type"] == "ack"}
    decisions, timeline, history, commands = [], [], [], []
    pm_after = {i: r["frame"] for r in records for i in r.get("followsPm") or []}
    replies = {r["attempt"]: r for r in records if r["type"] == "pm-result"}
    previous = None
    def brief(state):
        if not state:
            return ""
        me = next(x for x in state["seats"] if x["PlayerId"] == seat)
        hand = "、".join(label(x["card"]) for x in state["cards"] if x["zone"] == "Hand")
        return f"T{state['turn']} {state['phase']} {me['AvailableMana']}费 {me['ScoreTotal']}分 {hand}"
    counts = Counter()
    for r in records:
        kind = r["type"]
        frame = r.get("frame")
        state = frames.get(frame, {})
        names = {c["id"]: label(c["card"]) or "暗藏" for c in state.get("cards", [])}
        names.update({c["Uid"]: label(c["TemplateUid"]) for c in state.get("areas", [])})
        names.update({c["Uid"]: label(c["TemplateUid"]) for c in r.get("refs") or []})
        def card(uid):
            return names.get(uid, label(uid))
        def move(m):
            return " ".join([KINDS.get(m["kind"], m["kind"])] +
                            [card(u) for u in m.get("args") or [] if u])
        def answer(a):
            if a.get("Cancelled"):
                return "取消"
            values = []
            for key, value in a.items():
                if key == "RequestId" or value in (None, [], "", False, -1):
                    continue
                if isinstance(value, list):
                    value = "/".join(card(i) if isinstance(i, str) else str(i) for i in value)
                elif isinstance(value, str):
                    value = card(value)
                values.append(f"{key}={value}")
            return " ".join(values) or "未选"
        if kind == "pm":
            i = r["attempt"]
            ack = acks.get(i)
            status = "未确认" if ack is None else "接受" if ack else "拒绝"
            reply = replies.get(i, {})
            before = reply.get("frame", frame)
            after = pm_after.get(i)
            error = reply.get("error", "")
            if reply and reply["ok"] != ack:
                raise ValueError("PM回执不一致")
            commands.append([i, r["utc"], r["seat"], state.get("turn"), state.get("phase"),
                             r["command"], status, error, previous, frame, before, after,
                             brief(frames.get(before)), brief(frames.get(after))])
            history.append([state.get("turn"), frame, "PM", seat, r["command"], status, error])
            continue
        if kind == "combat":
            history.append([r["turn"], frame, r["contest"], r["winner"], card(r["area"]), r["points"], ""])
        if kind == "draw":
            counts["silver"] += int(r["silver"])
            history.append([r["turn"], frame, "银钥抓牌" if r["silver"] else "入手通知", seat, label(r["card"]), "", ""])
        if kind == "frame":
            for e in r["events"]:
                if e["kind"] not in ("Pass", "Phase"):
                    history.append([e["Turn"], frame, e["kind"], e["Seat"], e["name"] or e["ActionText"],
                                    e["TargetText"], e["result"]])
            players = {x["PlayerId"]: x for x in state["seats"]}
            me, enemy = players[seat], players[3-seat]
            hand = [label(c["card"]) for c in state["cards"] if c["zone"] == "Hand"]
            assets = Counter(c["owner"] for c in state["cards"] if c["zone"] == "AssetZone")
            marks = "、".join(f"{card(m['AreaUid'])} {m['P1']}/{m['P2']}" for m in state["marks"])
            timeline.append([frame, state["turn"], PHASES.get(state["phase"], state["phase"]), state["area"],
                             state["priority"], me["AvailableMana"], me["TemporaryMana"], assets[seat],
                             me["deck"], me["ScoreTotal"], "、".join(hand), enemy["hand"], assets[3-seat],
                             enemy["AvailableMana"], enemy["ScoreTotal"], marks])

        if kind not in ("intent", "choice"):
            continue
        ack = acks.get(r["attempt"])
        suggested = r.get("suggestion")
        if kind == "intent":
            actual = move(r)
            other = move(suggested) if suggested else ""
            def normalize(m):
                args = [u or "" for u in m.get("args") or []]
                while args and not args[-1]:
                    args.pop()
                return m["kind"], sorted(args) if m["kind"] == "MulliganReport" else args
            same = suggested and normalize(r) == normalize(suggested)
            options = list(dict.fromkeys(move(o) for o in r["candidates"] if o["kind"] != "Pass"))
        else:
            actual = answer(r["result"])
            other = answer(suggested) if suggested else ""
            same = suggested and r["result"] == suggested
            options = r.get("OptionLabels") or list(map(card, r.get("OptionUids") or []))
        diff = ("未确认" if ack is None else "拒绝" if not ack else "无建议" if not suggested
                else "一致" if same else "不同")
        counts[diff] += 1
        if ack and r["kind"] not in ("Pass", "InspectByHover"):
            previous = r["attempt"]
        decisions.append([r["attempt"], frame, state.get("turn"), PHASES.get(state.get("phase"), state.get("phase")),
                          state.get("area"), r["kind"], actual, other, diff, r.get("pmCount", 0), "、".join(o or "" for o in options)])
    out.mkdir(parents=True, exist_ok=True)
    table(out/"操作对照.csv", ["序号","帧","回合","阶段","地区槽","类型","玩家","BOT建议","比较","此前PM次数","候选含目标（不含让过）"], decisions)
    table(out/"局面.csv", ["帧","回合","阶段","地区槽","行动权座位","可用费","临时费","资产","牌库","我分","手牌","敌手牌数","敌资产","敌可用费","敌分","势力标记P1/P2"], timeline)
    table(out/"PM修正.csv", ["序号","UTC时间","座位","回合","阶段","PM命令","服务端回执","原因","前一次已接受的非让过操作",
                           "发送时帧","回执前帧","回执后首帧","回执前","回执后"], commands)
    table(out/"结算.csv", ["回合","帧","事件","座位或获胜者","来源或地区","目标或点数","结算内容"], history)
    summary = dict(file=path.name, purpose=header["purpose"], deck=header["deck"].get("deckName"),
                   seat=seat, opponent=header["opponent"], profile=header["profile"], difficulty=header["difficulty"],
                   frames=len(frames), completed=end.get("completed", False), winner=end.get("winner"),
                   score=end.get("score"), reason=end.get("reason"), pmCommands=len(commands),
                   firstPm=commands[0][0] if commands else None,
                   reviewErrors=end.get("reviewErrors"), counts=dict(counts))
    (out/"摘要.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), "utf-8")
    return summary


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("file", nargs="?", type=Path, help="默认读取本机最新一局")
    ap.add_argument("--out", type=Path)
    ap.add_argument("--test", action="store_true", help="只允许读取指定的集成测试样本")
    args = ap.parse_args()
    path = args.file
    if not path:
        if args.test:
            ap.error("测试模式需要指定文件")
        folder = Path(os.environ["APPDATA"])/"Godot/app_userdata/UWPro/human-demonstrations"
        path = max(folder.glob("*.jsonl"), key=lambda x: x.stat().st_mtime_ns, default=None)
        if not path:
            raise SystemExit("尚无本地真人示范记录")
    dest = args.out or path.parent/"review"/path.stem
    print(json.dumps(review(path, dest, args.test), ensure_ascii=False))
    print(dest)
