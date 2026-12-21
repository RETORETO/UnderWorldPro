"""Find losses with a visible engine and cards in hand in offline evaluation receipts."""
import argparse
import csv
import json
from pathlib import Path

import bot_batch as batch
from bot_timing_study import code, frames


def loss_window(folder, anchor, min_hand, turns):
    receipt = batch.load(folder / "receipt.json")
    spec = batch.load(folder / "input.json")
    raw = Path(receipt["path"]).read_bytes()
    if batch.sha(raw) != receipt["reportSha"]:
        raise ValueError(f"Report fingerprint mismatch in {folder}")
    game = json.loads(raw)
    seat = receipt["seat"]
    result = game["Result"]
    if not (spec["Purpose"] == game["Purpose"] == "evaluation" and game["FairPlay"]
            and game["Outcome"] == "terminal" and result["Winner"] in (1, 2)
            and receipt["winner"] == result["Winner"] and game["Seed"] == spec["Seed"]
            and game["ActionsSha256"] == receipt["actionHash"]
            and not any(game["HardDeckReorders"]) and not game["Rejections"]
            and not game["AcknowledgedNoOps"]):
        raise ValueError(f"Not a clean competitive evaluation in {folder}")
    if result["Winner"] == seat:
        return None
    end = result["Turn"]
    first = last = None
    for frame in frames(folder, seat):
        state = frame["state"]
        turn = state[0]
        if turn < max(1, end - turns):
            continue
        decision = game["ActionDecisions"][frame["index"]]
        if (decision["Seat"], decision["Turn"]) != (seat, turn):
            raise ValueError(f"Trace mismatch in {folder}")
        cards = frame["cards"]
        count = sum(c["flags"][0] in (6, 8) and c["flags"][2] == 1
                    and not c["flags"][4] and code(c) == anchor for c in cards)
        hand = [code(c) for c in cards if c["flags"][:2] == [0, 1]]
        if first is None and turn < end and count and len(hand) >= min_hand:
            first = [turn, frame["index"], state[5], state[27], state[28], len(hand), " ".join(hand)]
        last = [turn, frame["index"], count, state[27], state[28]]
    if last is None:
        raise ValueError(f"No action trace in the selected window in {folder}")
    if first is None:
        return None
    players = spec["Seats"]
    return [spec["Seed"], players[seat-1]["Id"], players[2-seat]["Id"], seat,
            spec["FirstPlayer"], end, *first, *last, int(game["TerminalEvidence"].startswith("Terminal draw"))]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("profile", type=Path, help="Directory with one evaluation subdirectory per game")
    parser.add_argument("output", type=Path)
    parser.add_argument("--anchor", required=True, help="Face-up card code, e.g. XG001")
    parser.add_argument("--min-hand", type=int, default=5)
    parser.add_argument("--turns", type=int, default=2)
    parser.add_argument("--seeds", type=Path, help="JSON list of exact paired seeds")
    args = parser.parse_args()
    if args.min_hand < 0 or args.turns < 1:
        parser.error("Invalid hand size or turn window")
    if args.seeds:
        seeds = batch.load(args.seeds)
        if not all(type(n) is int for n in seeds) or len(set(seeds)) != len(seeds):
            parser.error("Expected unique integer seeds")
        folders = [args.profile / str(n) for n in seeds]
    else:
        folders = sorted(d for d in args.profile.iterdir() if d.is_dir() and d.name.isdigit())
    if not folders:
        parser.error("No evaluation folders")
    rows = []
    for folder in folders:
        row = loss_window(folder, args.anchor, args.min_hand, args.turns)
        if row:
            rows.append(row)
    with args.output.open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow("种子 己方 对手 席位 先手 结束回合 筛中回合 决策索引 余费 对手分 门槛 手牌数 手牌 最后回合 最后索引 最后核心数 最后对手分 最后门槛 抓空".split())
        writer.writerows(rows)
    print(f"{len(rows)} of {len(folders)} games matched")


if __name__ == "__main__":
    main()
