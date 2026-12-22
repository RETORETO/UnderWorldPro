"""生成玩家端三档参数表。增量换版沿用未晋级的现行配置，无目录时可生成全零回退表。"""
import argparse
import re
from pathlib import Path

import bot_batch as b
from BOT多轮训练 import (LEVELS, selection, fixed_gate, evaluate, pairing, proposal,
                   advance, pick_trial, trial_for_level)
from BOT离线训练 import traces


def catalog():
    source = (b.ROOT / "Script/IO/BotDeckCatalog.cs").read_text(encoding="utf-8-sig")
    first = re.search(r'DefaultBotName = "([^"]+)"', source)[1]
    found = re.findall(r'new\("([a-z0-9-]+)", "([^"]+)"\)', source.replace(', DefaultBotName)', f', "{first}")'))
    b.require(len(dict(found)) == len(found) and found, "内置卡组 ID 不唯一或未找到")
    return {k: b.sha((b.ROOT / "Decks" / (name + ".json")).read_bytes().removeprefix(b"\xef\xbb\xbf")) for k, name in found}


def checked(folder, decks):
    report = b.load(folder / "多轮报告.json")
    subject = report["Subject"]
    study = b.load(folder / "study.json")
    lock = b.load(folder / "lock.json")
    choices = b.load(folder / "choices.json")
    b.require(subject in decks and report["Status"] == "completed" and not report["Anomalies"] and
              report["Games"] == report["Planned"] and report["Choices"] == choices and
              report["Lock"] == lock and lock["DeckSha256"] == decks[subject] and
              lock["Archetype"] == subject and [c["Difficulty"] for c in choices] == list(LEVELS),
              "卡组、版本、档位或评测证据不完整")
    config = study["Plan"]
    bases = study["Bases"]
    b.require(study["Version"] == 2 and bases == lock["Bases"] and set(bases) == set(LEVELS),
              "缺少分档基线或锁定基线不一致")
    current = parent = history = bases[study["TrainingLevel"]]
    rounds = len(config["Seeds"])
    ordered = [f"round-{i+1:02d}" for i in range(rounds)] + ["evaluation-" + level for level in LEVELS]
    owner = b.sha(b.encode([str(folder), study]))
    ledger = b.load(Path(study["Ledger"]))
    b.require(current == study["Current"] == report["Rollback"] == lock["Rollback"]
              and subject == config["Subject"]["Id"]
              and lock["Owner"] == owner and any(entries.get(owner, {}).get("Lock") == b.sha(b.encode(lock))
                                                 for entries in ledger.values())
              and [s["Folder"] for s in report["Stages"]] == ordered,
              "当前基线、训练轮次、锁定记录或留出样本账本不匹配")
    viable, count = [], 0
    for i, stage in enumerate(report["Stages"]):
        path = folder / stage["Folder"]
        manifest = b.manifest_data(path / "manifest.json")
        plan = manifest["Plan"]
        b.require(manifest["Runtime"] == study["Runtime"] == b.fingerprint(manifest["Jobs"], plan) and
                  len(manifest["Jobs"]) == len(manifest["Rows"]) and not manifest["Remaining"],
                  "回执不完整或当前引擎、卡组与评测不一致")
        jobs = {job["Id"]: job for job in manifest["Jobs"]}
        count += len(jobs)
        b.require((path / "gate.json").exists(), "缺少候选固定局面验收")
        assembly = fixed_gate(path, None, 0, manifest["Runtime"], plan["Subject"], plan["Candidate"])
        for row in manifest["Rows"]:
            b.verify_receipt(path, jobs[row["Id"]], manifest, row)
        if i < rounds:
            trial = proposal(config, parent, i + 1)
            b.require(plan == pairing(config, parent, trial, history, i + 1, study["TrainingLevel"])
                      and trial == stage["Candidate"], "训练排程、历史对手或候选被替换")
            actual = evaluate(path, manifest, assembly, config)
            actual["ChangedPairs"] = traces(path, manifest)[2]
            b.require(actual == stage["Metrics"], "训练汇总与原始对局不一致")
            parent, history, _ = advance(current, parent, history, stage, viable)
            continue
        trained, trial = pick_trial(current, parent, viable)
        b.require(trained == lock["Trained"] and trial == lock["Trial"], "锁定候选与训练回执不一致")
        level = plan["Subject"]["Difficulty"]
        level_trial = trial_for_level(bases[level], lock["Trial"])
        b.require(stage["Folder"] == "evaluation-" + level and plan["Candidate"] == level_trial
                  and plan == pairing(study["Plan"], bases[level], level_trial, bases[level], None, level),
                  "独立评测输入变动")
        actual = evaluate(path, manifest, assembly, study["Plan"])
        b.require(actual == stage["Metrics"], "评测汇总与原始对局不一致")
        use, reason = selection(actual, trained)
        expected = level_trial if use else bases[level]
        choice = next(c for c in choices if c["Difficulty"] == level)
        b.require(choice["Id"] == subject and choice["Archetype"] == subject and choice["DeckSha256"] == decks[subject]
                  and choice.get("StrategyVersion", "baseline") == expected.get("StrategyVersion", "baseline")
                  and choice["Reason"] == reason
                  and choice["Parameters"] == expected["Parameters"] and choice["ParameterVersion"] == expected["ParameterVersion"],
                  "发布参数和独立评测结论不一致")
    b.require(report["Games"] == count, "局数与训练及评测回执不一致")
    return choices


def previous_profiles(path, decks, additions=()):
    if path is None:
        return {}
    root = b.load(path)
    data = root["Data"]
    b.require(data["Schema"] == 1 and data["StrategyVersion"] == "baseline"
              and root["Sha256"] == b.sha(b.encode(data)), "现行参数表损坏或不兼容")
    previous = {}
    for entry in data["Profiles"]:
        key = entry["Id"], entry["Difficulty"]
        b.require(key not in previous and key[0] in decks and key[1] in LEVELS and entry["Archetype"] == key[0]
                  and entry["DeckSha256"] == decks[key[0]] and entry["Rollback"] == "baseline"
                  and entry["ParameterVersion"] and (entry["ParameterVersion"] != "baseline"
                  or entry["Parameters"] == b.DEFAULT_WEIGHTS), "现行参数表的卡组、档位或回退版本不符")
        strategy = entry.get("StrategyVersion", "baseline")
        b.require(strategy == "baseline" or
                  (key[0], strategy) in {("yellow-white-spells", "spell-force-window"),
                      ("blue-black-throne", "blue-black-throne-street-lane"), ("red-black-modern", "bell-keeper-v1"),
                      ("bell-mages", "bell-mages-v2"), ("radio-luoteren", "radio-v2"), ("revival", "revival-v2")} or
                  (key[0], strategy) in {("white-anglican", "angel-tenure"), ("white-anglican", "angel-pivot"), ("green-black-renown", "renown-victory")} or
                  key[0] == "red-black-bell" and
                  (strategy in ("curve-basic", "curve-basic-patient") if key[1] == "Normal"
                   else strategy in ("curve-host", "curve-stakes", "curve-patient-eye")),
                  "未知策略或档位不符")
        params = entry["Parameters"]
        b.require(set(params) == set(b.DEFAULT_WEIGHTS) and all(type(v) in (int, float) and
                  abs(v) <= (12 if k == "AssetBias" else 6) for k, v in params.items()), "现行权重范围错误")
        previous[key] = entry
    for key in additions:
        b.require(key in decks and all((key, level) not in previous for level in LEVELS),
                  "仅允许补入已注册且整套缺失的新卡组")
        for level in LEVELS:
            previous[key, level] = dict(Id=key, Difficulty=level, Archetype=key, DeckSha256=decks[key],
                                        ParameterVersion="baseline", Parameters=b.DEFAULT_WEIGHTS, Rollback="baseline")
    b.require(len(previous) == len(decks) * len(LEVELS), "现行参数表缺少档位")
    return previous


def freeze(paths, dest, report_path, base=None, additions=(), bell_strategy=None):
    b.require(bell_strategy is None or ("red-black-bell" in additions and bell_strategy in ("curve-host", "curve-stakes")),
              "鸣钟策略只可随新注册卡组显式绑定")
    live = b.ROOT / "Cards/bot_release.json"
    b.require(dest.resolve() != live.resolve() and (not report_path or report_path.resolve() != live.resolve()),
              "请在独立目录生成待审核的冻结表和报告")
    if paths and base is None:
        base = live
    decks = catalog()
    b.require(not additions or (base and not paths), "扩充名单须单独提供 --base，不接受评测目录")
    b.require(not report_path or report_path.resolve() != dest.resolve(), "报告与冻结表不能使用同一文件")
    previous = previous_profiles(base, decks, additions)
    selected = {}
    for path in paths:
        bases = b.load(path / "study.json")["Bases"]
        for row in checked(path.resolve(), decks):
            key = row["Id"], row["Difficulty"]
            b.require(key not in selected, "重复选择同一卡组同一档")
            incumbent = previous[key]
            current = bases[key[1]]
            b.require(current["StrategyVersion"] == incumbent.get("StrategyVersion", "baseline") and current["ParameterVersion"] == incumbent["ParameterVersion"],
                      f"{key} 现行版本已变更")
            b.require(current["Parameters"] == incumbent.get("Parameters", b.DEFAULT_WEIGHTS),
                      f"{key} 评测对照不是现行版本，不能替换")
            if row["Parameters"] == current["Parameters"]:
                row["ParameterVersion"] = incumbent.get("ParameterVersion", "baseline")
            selected[key] = row
    rows, notes = [], []
    for key, digest in decks.items():
        for level in LEVELS:
            choice = selected.get((key, level), previous.get((key, level), {}))
            params = choice.get("Parameters", b.DEFAULT_WEIGHTS)
            b.require(set(params) == set(b.DEFAULT_WEIGHTS) and all(type(v) in (int, float) and
                      abs(v) <= (12 if k == "AssetBias" else 6) for k, v in params.items()), "权重范围错误")
            version = "baseline" if params == b.DEFAULT_WEIGHTS else choice["ParameterVersion"]
            b.require(version != "baseline" or params == b.DEFAULT_WEIGHTS, "基线必须为零偏移")
            rows.append(dict(Id=key, Difficulty=level, DeckSha256=digest, Archetype=key, Parameters=params,
                             ParameterVersion=version, Rollback="baseline"))
            strategy = previous.get((key, level), {}).get("StrategyVersion", "baseline")
            if key == "red-black-bell" and bell_strategy:
                strategy = "curve-basic" if level == "Normal" else bell_strategy
            if strategy != "baseline":
                rows[-1]["StrategyVersion"] = strategy
            notes.append(dict(Id=key, Difficulty=level, Version=version, Evaluated=(key, level) in selected,
                              Reason=choice.get("Reason", "本次未独立评测，沿用现行配置")))
    data = dict(Schema=1, StrategyVersion="baseline", Profiles=rows)
    raw = b.encode(data)
    digest = b.sha(raw)
    b.save(dest, b'{"Data":' + raw + b',"Sha256":"' + digest.encode() + b'"}\n')
    if report_path:
        b.save(report_path, dict(Sha256=digest, Choices=notes))
    print(f"冻结 {len(rows)} 项，使用非基线参数 {sum(r['Version']!='baseline' for r in notes)} 项，摘要 {digest}")


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("folders", nargs="*", type=Path, help="已完成独立评测的目录。省略时生成全零回退表")
    ap.add_argument("-o", "--out", required=True, type=Path)
    ap.add_argument("--report", type=Path)
    ap.add_argument("--base", type=Path, help="增量换版时核对并继承已有冻结表，有评测目录时默认继承 Cards/bot_release.json")
    ap.add_argument("--add-id", action="append", default=[], help="为新注册卡组生成三档零偏移，须配合 --base")
    ap.add_argument("--bell-strategy", choices=("curve-host","curve-stakes"), help="首次注册鸣钟，简单档固定为 curve-basic")
    args = ap.parse_args()
    freeze(args.folders, args.out, args.report, args.base, args.add_id, args.bell_strategy)
