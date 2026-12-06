using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

/// <summary>
/// 【UWPro ⇄ UWM 等效差分预言机 · UWPro 侧投影导出器】
/// ---------------------------------------------------------------------------
/// 与 <UWM根>\docs\uwp-crosscheck\tools\export-uwm-trace.mjs 共享同一份
/// equivalence-scenario.json 作为唯一 (I, C) 输入。本脚本：
///   1. 用 GameInitializer 建局（不调 StartMatch，避免默认洗牌/发牌/地区随机）；
///   2. 按场景显式注入固定初始状态 I（手牌/牌库/资产/先手/回合/阶段/优先权）；
///   3. 按同一串语义命令 C 驱动真实 UWPro 引擎；
///   4. 在每个 L0 原子采样点用现成的 BuildSnapshot() + SnapshotSerializer 导出原始快照。
///
/// 归一化（UWPro 原始快照 → 与 project(s) 同 schema 的 P2）在 UWM 侧
/// tools/compare-projections.mjs 完成；本脚本不判定 P1 == P2，只如实导出。
///
/// 运行（Godot 4.7 mono headless）：
///   Godot_..._console.exe --headless --path <工程根> --script res://Script/Tools/EquivalenceProjectionRunner.cs
/// 输入/输出路径由环境变量 EQUIV_SCENARIO / EQUIV_OUT 指定（见下方常量），默认值留空即强制显式指定。
///
/// 设计纪律：只新增本文件，不改动 UWPro 任何既有逻辑；失败时写 .error.json 并退出码 1。
/// </summary>
public partial class EquivalenceProjectionRunner : SceneTree
{
    /// <summary>【第 ⑨ 轮·逐卡效果差分】场景/输出路径可被环境变量覆盖，
    /// 以便同一次二进制的导出器逐卡跑 N 个 (I, C) 场景（每卡一个独立进程，避免引擎单例跨场景残留）。
    /// 未设置时保持原默认值，既有单场景复跑行为不变。</summary>
    private static string EnvOr(string name, string fallback)
    {
        string v = System.Environment.GetEnvironmentVariable(name);
        return string.IsNullOrEmpty(v) ? fallback : v;
    }

    private static readonly string ScenarioPath = EnvOr("EQUIV_SCENARIO", "");
    private static readonly string OutPath = EnvOr("EQUIV_OUT", "");
    private static readonly string ErrorPath = OutPath + ".error.json";
    private static readonly string CardIndexPath = ProjectSettings.GlobalizePath("res://Cards/card_index.json");

    // 场景里每张实例的语义引用 -> UWPro 实例 UID；供 UWM 侧归一化器对齐稳定身份键
    private readonly Dictionary<string, string> _refToUid = new Dictionary<string, string>();
    private readonly Dictionary<string, string> _uidToRef = new Dictionary<string, string>();
    private readonly Dictionary<string, string> _cardNameByTemplateUid = new Dictionary<string, string>();
    private readonly List<string> _assetUids = new List<string>();
    // 【第 ⑫ 轮】UWM 玩家号 -> 本方秘社实例 UID。society 目标在 UWM 是抽象字面量
    // `society:{p}`，在 UWPro 是 CouncilZone 里的一张 CardInstance（TargetKind.Council）。
    // 只有场景显式声明 society 目标时才登记，且不写进 _refToUid ⇒ 投影器按 uncovered 跳过。
    private readonly Dictionary<int, string> _councilUidByUwmPlayer = new Dictionary<int, string>();
    private readonly List<Sample> _samples = new List<Sample>();
    private readonly List<CommandRecord> _commands = new List<CommandRecord>();
    private readonly List<string> _errors = new List<string>();
    // 【第 ㉑ 轮 / A】TRIGGER_CHOICE：把「玩家发动 / 放弃可选触发 + 点选目标」写进 (I,C)。
    // 本导出器在 Run() 里预扫 C，仅在场景真的含该命令时安装 ScriptedTriggerView；
    // 既有场景（不含该命令）_view 仍为 null ⇒ RunTriggerPhase 走原降级路径，输出逐字节不变。
    private readonly List<ScriptedChoice> _scriptedChoices = new List<ScriptedChoice>();
    private int _choiceCursor = 0;
    private GameInitializer _game;
    private JsonElement _scenario;
    private Dictionary<string, IndexEntry> _index;

    private sealed class IndexEntry
    {
        public string ResPath;
        public string CardName;
    }

    private sealed class Sample
    {
        public string Sp;
        public string Ao;
        public string When;
        public string RawJson;
        public string Digest;
        public bool Failed;
        // CR-07：窗口让过记录 / 决策请求是否可见。GameSnapshot 不导出，
        // 由本导出器只读补出，供 UWM 侧归一化器真实比对（不再用占位空值冒充）。
        public int[] PassRecord;
        public bool PendingInputPresent;
    }

    private sealed class CommandRecord
    {
        public string Semantic;
        public string Ao;
        public string Sp;
        public bool Failed;
        public string Detail;
    }

    /// <summary>一条声明式玩家选择输入（由场景 C 的 TRIGGER_CHOICE 命令预扫得到）。</summary>
    private sealed class ScriptedChoice
    {
        public int Player;
        public string CardKey;
        public string SourceRef;               // {uwmPlayer}:hand:{cardKey}:{occurrence}
        public string Event;
        public bool Fire;
        public List<string> TargetRefs = new List<string>();
        public bool Matched;                    // 是否真的在触发排序窗口命中了一条触发
        public bool Reported;                   // 对应命令是否已被 ApplySemantic 校验过
        public string Applied;                  // 注入明细，写进 commandFlowC.detail 便于追溯
    }

    /// <summary>
    /// 【第 ㉑ 轮 / A】脚本化触发排序视图。
    /// UWPro 的进场可选触发在 headless 下走「无视图 → 确定性兜底取第一个候选」；
    /// 本视图只做两件引擎本来就允许的事，不修改任何引擎逻辑：
    ///   · fire=false：把该触发留在排序窗口、不入堆叠（＝玩家放弃可选触发，L0 08 8.3.3）；
    ///   · fire=true + targets：入堆叠前把 t.SelectedTargetUid 预选为玩家点选的那张
    ///     （与 PreSelectTargetsThenPushAll 的「目标已选定 ⇒ 跳过取目标」同一口径）。
    /// 未被脚本匹配的触发一律原样放行，并等价于 headless 确定性兜底取第一个合法候选。
    /// </summary>
    private sealed class ScriptedTriggerView : Script.Interfaces.ITriggerView
    {
        private readonly EquivalenceProjectionRunner _owner;
        public ScriptedTriggerView(EquivalenceProjectionRunner owner) { _owner = owner; }

        public void OpenTriggerOrderForPlayer(int ownerPlayerId,
            List<Script.Data.Effects.StackEffectInstance> triggers,
            Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, Action onDone)
        {
            _owner.ApplyScriptedChoices(triggers, out var ordered);
            onEnterStack?.Invoke(ordered);
            onDone?.Invoke();
        }

        public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger,
            List<string> validTargetUids, Action<string> onPicked)
        {
            // 未预选的触发：与「_view == null」时的确定性兜底完全等价，不伪造玩家选择。
            onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : "");
        }

        public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
    }

    public override void _Initialize()
    {
        // 路径全部走环境变量：仓库不携带任何本机目录（公开仓库要求）。
        if (string.IsNullOrEmpty(ScenarioPath) || string.IsNullOrEmpty(OutPath))
        {
            GD.PrintErr("[EquivRunner] 需要设置环境变量 EQUIV_SCENARIO（场景 JSON）与 EQUIV_OUT（输出 JSON）");
            Quit(1);
            return;
        }
        try
        {
            Run();
            WriteOutput();
            GD.Print("[EquivRunner] 导出完成: " + OutPath);
            Quit(0);
        }
        catch (Exception ex)
        {
            GD.PrintErr("[EquivRunner] FAILED: " + ex);
            try
            {
                File.WriteAllText(ErrorPath, JsonSerializer.Serialize(new
                {
                    side = "UWPro",
                    failed = true,
                    error = ex.ToString(),
                    samplesCollected = _samples.Count,
                    errors = _errors,
                }, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            }
            catch { /* 不掩盖原始异常 */ }
            Quit(1);
        }
    }

    private static Dictionary<string, IndexEntry> LoadIndex()
    {
        var map = new Dictionary<string, IndexEntry>();
        using var doc = JsonDocument.Parse(File.ReadAllText(CardIndexPath));
        foreach (var e in doc.RootElement.GetProperty("Cards").EnumerateArray())
        {
            string uid = e.GetProperty("UID").GetString();
            string path = e.GetProperty("ResPath").GetString();
            string name = e.GetProperty("CardName").GetString();
            map[uid] = new IndexEntry { ResPath = path, CardName = name };
        }
        return map;
    }

    private void Run()
    {
        _scenario = JsonDocument.Parse(File.ReadAllText(ScenarioPath)).RootElement.Clone();
        _index = LoadIndex();
        CollectScriptedChoices();

        // ---- 1. 建局：只装配 Manager，不调 StartMatch（避免洗牌 / 起手 / 地区随机）----
        _game = new GameInitializer { DebugSeed = 1 };
        Root.AddChild(_game);                 // 让各 Manager 的 _Ready() 触发（CardManager.Instance 等）
        _game.InitializeAll();
        // 【第 ㉑ 轮 / A】只在场景显式声明 TRIGGER_CHOICE 时安装脚本化触发排序视图。
        // 既有场景 _scriptedChoices 为空 ⇒ 不调用 SetTriggerView ⇒ _view 仍为 null，
        // RunTriggerPhase 走原「无视图降级」路径，4/4 结构基线与 122 张效果基线不受影响。
        if (_scriptedChoices.Count > 0)
            _game.TurnManager.SetTriggerView(new ScriptedTriggerView(this));
        _game.DeckManager.SetDeckPlayer1(new List<CardInstance>());
        _game.DeckManager.SetDeckPlayer2(new List<CardInstance>());
        _game.ZoneManager.ClearHand(1);
        _game.ZoneManager.ClearHand(2);
        // InitializeAll 会重放卡组并装上默认秘社；共同 I 不定义秘社 ⇒ 默认清掉，
        // 避免「引擎自建实例」污染两侧可比字段（第 ③ 步已把秘社开局登记为 uncovered）。
        // 【第 ⑫ 轮】例外：场景显式以 `society:{p}` 为打出目标时，本方秘社是**该 (I,C) 的必要目标物件**，
        // 清掉会让「结附于本方秘社」类卡按 L0 09 章判目标丢失而直接进墓地 ⇒ 两侧不在同一 (I,C)。
        // 故按场景需求保留对应玩家的默认秘社，并把其实例 UID 作为 targetCardUid 传给 PlayCard。
        // 不写进 _refToUid ⇒ 它不参与效果面投影（与第 ③ 步「秘社开局 uncovered」口径一致）。
        var requiredCouncilPlayers = RequiredSocietyPlayers();
        for (int pid = 1; pid <= 2; pid++)
        {
            if (!requiredCouncilPlayers.Contains(pid - 1))
            {
                _game.ZoneManager.ClearCouncilZone(pid);
                continue;
            }
            var councils = _game.ZoneManager.GetZoneCards(CardZone.CouncilZone, pid);
            if (councils == null || councils.Count == 0)
                throw new Exception($"场景声明 society:{pid - 1} 目标，但 UWPro 无本方秘社实例（fail-closed，不静默兜底）");
            _councilUidByUwmPlayer[pid - 1] = councils[0].UID;
        }
        _game.StackManager.ClearAll();

        // ---- 2. 按场景注入固定 I ----
        // 【第 ⑩ 轮 / M1】可选地区板：只在场景声明 initial.areas 时建立，
        // 用固定 UID district:0/1/2 与 UWM 侧 s.districts[*].id 对齐。
        // 基线场景不声明 ⇒ areaCards / worldDeck 完全不变（4/4 结构基线不受影响）。
        SetupScenarioAreas();
        InjectInitialState();

        // ---- 3. 固定回合坐标（与 UWM 侧 equivalence-scenario.json::initial 对齐）----
        _game.TurnManager.TurnCount = 1;
        _game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
        _game.TurnManager.FirstPlayerId = 1;   // UWPro 1|2 -> UWM 0|1
        _game.TurnManager.PriorityPlayerId = 1;

        // 注入过程可能触发持续能力入栈；采样前清空，保证 SP0 是纯粹的 I
        _game.StackManager.ClearAll();

        Capture("SP0", "I", "建立固定初始状态 I 之后");

        // ---- 4. 按同一串语义命令驱动 ----
        foreach (var c in _scenario.GetProperty("commands").EnumerateArray())
        {
            string semantic = c.GetProperty("semantic").GetString();
            string ao = c.GetProperty("ao").GetString();
            string sp = c.GetProperty("sp").GetString();
            string detail;
            bool failed = false;
            try
            {
                detail = ApplySemantic(semantic, c);
            }
            catch (Exception ex)
            {
                failed = true;
                detail = ex.GetType().Name + ": " + ex.Message;
                _errors.Add(semantic + ": " + detail);
            }
            _commands.Add(new CommandRecord
            {
                Semantic = semantic, Ao = ao, Sp = sp, Failed = failed, Detail = detail,
            });
            Capture(sp, ao, semantic + (failed ? " 失败" : " 完成"), failed);
        }
    }

    /// <summary>
    /// 【第 ㉑ 轮 / A】预扫命令串 C 里的 TRIGGER_CHOICE，登记为「声明式玩家选择输入」。
    /// 选择必须在打出该卡的触发排序窗口消费（UWPro 入堆叠前选目标、UWM 在 resolve 后弹窗），
    /// 故这里只收集，真正注入由 ScriptedTriggerView 完成；两侧时序差异见
    /// effect-behavior-contract.md §15（CR-45：选择输入时序适配，只保证决策与结算结果可比）。
    /// </summary>
    private void CollectScriptedChoices()
    {
        if (!_scenario.TryGetProperty("commands", out var cmds)) return;
        foreach (var c in cmds.EnumerateArray())
        {
            if (!c.TryGetProperty("semantic", out var sem) || sem.GetString() != "TRIGGER_CHOICE") continue;
            var a = c.GetProperty("args");
            var ch = new ScriptedChoice
            {
                Player = a.GetProperty("player").GetInt32(),
                CardKey = a.GetProperty("cardKey").GetString(),
                Event = a.TryGetProperty("event", out var ev) ? ev.GetString() : null,
                Fire = a.GetProperty("fire").GetBoolean(),
            };
            int occurrence = a.TryGetProperty("occurrence", out var occ) ? occ.GetInt32() : 0;
            ch.SourceRef = $"{ch.Player}:hand:{ch.CardKey}:{occurrence}";
            if (a.TryGetProperty("targets", out var targets))
            {
                foreach (var t in targets.EnumerateArray())
                {
                    if (t.ValueKind == JsonValueKind.String) ch.TargetRefs.Add(t.GetString());
                    else if (t.TryGetProperty("ref", out var r)) ch.TargetRefs.Add(r.GetString());
                }
            }
            _scriptedChoices.Add(ch);
        }
    }

    /// <summary>把一条待入栈触发与尚未消费的脚本选择配对：以来源卡实例 UID 为唯一键。</summary>
    private ScriptedChoice MatchScriptedChoice(Script.Data.Effects.StackEffectInstance t)
    {
        string srcUid = t.Source?.UID;
        if (string.IsNullOrEmpty(srcUid)) return null;
        foreach (var ch in _scriptedChoices)
        {
            if (ch.Matched) continue;
            if (!_refToUid.TryGetValue(ch.SourceRef, out var expected) || expected != srcUid) continue;
            // 只把 entry 选择匹配到进场触发，避免误伤同卡的其它触发
            if (!string.IsNullOrEmpty(ch.Event) && ch.Event == "entry" && t.EffectDataRef != null
                && !string.Equals(t.EffectDataRef.Timing.ToString(), "EnterTrigger",
                    StringComparison.OrdinalIgnoreCase)) continue;
            return ch;
        }
        return null;
    }

    private void ApplyScriptedChoices(List<Script.Data.Effects.StackEffectInstance> triggers,
        out List<Script.Data.Effects.StackEffectInstance> ordered)
    {
        ordered = new List<Script.Data.Effects.StackEffectInstance>();
        foreach (var t in triggers ?? new List<Script.Data.Effects.StackEffectInstance>())
        {
            var ch = MatchScriptedChoice(t);
            if (ch == null) { ordered.Add(t); continue; }
            ch.Matched = true;
            if (!ch.Fire)
            {
                // 玩家放弃可选触发 ⇒ 留在触发排序窗口、不入堆叠（与 L0 08 8.3.3 一致）。
                ch.Applied = "fire=false → 触发未入堆叠（玩家放弃可选触发）";
                GD.Print("[EquivRunner] TRIGGER_CHOICE " + ch.CardKey + " 玩家放弃 ⇒ 触发不入堆叠");
                continue;
            }
            if (ch.TargetRefs.Count > 0)
            {
                if (!_refToUid.TryGetValue(ch.TargetRefs[0], out var targetUid))
                    throw new Exception("TRIGGER_CHOICE 目标语义引用无法解析: " + ch.TargetRefs[0]);
                // 与 PreSelectTargetsThenPushAll 同一口径：目标已选定 ⇒ EnsureTargetThenPush 跳过取目标。
                t.SelectedTargetUid = targetUid;
                ch.Applied = $"fire=true → 入堆叠前预选目标 {ch.TargetRefs[0]} -> {targetUid}";
                GD.Print("[EquivRunner] TRIGGER_CHOICE " + ch.CardKey + " 预选目标 " + ch.TargetRefs[0]);
            }
            else
            {
                ch.Applied = "fire=true → 未指定目标，沿用引擎合法候选";
            }
            ordered.Add(t);
        }
    }

    /// <summary>
    /// 【第 ⑫ 轮】扫描命令串 C，返回需要保留本方秘社实例的 UWM 玩家号集合。
    /// 只看 PLAY_CARD / ACTIVATE 的显式 society 目标；默认场景（4/4 结构基线）两者都不含 ⇒ 返回空集，
    /// 秘社区照旧清空、命令明细照旧不变，基线哈希不受影响。
    /// </summary>
    private HashSet<int> RequiredSocietyPlayers()
    {
        var need = new HashSet<int>();
        if (!_scenario.TryGetProperty("commands", out var cmds)) return need;
        foreach (var c in cmds.EnumerateArray())
        {
            if (!c.TryGetProperty("semantic", out var sem)
                || (sem.GetString() != "PLAY_CARD" && sem.GetString() != "ACTIVATE")) continue;
            if (!c.TryGetProperty("args", out var a)) continue;
            if (!a.TryGetProperty("targets", out var targets)) continue;
            foreach (var t in targets.EnumerateArray())
            {
                if (!t.TryGetProperty("kind", out var k) || k.GetString() != "society") continue;
                if (t.TryGetProperty("player", out var pl)) need.Add(pl.GetInt32());
            }
        }
        return need;
    }

    /// <summary>
    /// 【第 ⑩ 轮 / M1】按场景声明建立固定地区板。
    /// headless 下 InitializeAll 不调 StartMatch，AreaManager 的地区注册表是空的
    /// ⇒ GetOrderedAreaUids() 返回空，district 目标会被解析成 UNMAPPED。
    /// 这里显式注册固定 UID，避免引入随机地区；地区不参与效果面投影，故不改变可比字段。
    /// </summary>
    private void SetupScenarioAreas()
    {
        var initial = _scenario.GetProperty("initial");
        if (!initial.TryGetProperty("areas", out var spec)) return;
        int count = spec.GetInt32();
        var instances = _game.AreaManager.DrawInitialAreas(count);
        for (int i = 0; i < instances.Count; i++)
            _game.AreaManager.RegisterArea($"district:{i}", i + 1, instances[i]);
    }

    private void InjectInitialState()
    {
        var initial = _scenario.GetProperty("initial");
        string assetName = _scenario.GetProperty("assetCardName").GetString();

        // 场景卡别名 -> (UWPro 模板 UID, 中文卡名)
        var cardByKey = new Dictionary<string, (string Uid, string Name)>();
        foreach (var c in _scenario.GetProperty("cards").EnumerateArray())
        {
            string key = c.GetProperty("key").GetString();
            string uid = c.GetProperty("uwproUid").GetString();
            string name = c.GetProperty("uwproCardName").GetString();
            if (!_index.ContainsKey(uid))
                throw new Exception("card_index.json 找不到模板 UID: " + uid);
            if (_index[uid].CardName != name)
                throw new Exception($"中文卡名不一致: {uid} UWPro={_index[uid].CardName} 场景={name}");
            cardByKey[key] = (uid, name);
            _cardNameByTemplateUid[uid] = name;
        }

        var players = initial.GetProperty("players").EnumerateArray().ToList();
        for (int i = 0; i < players.Count; i++)
        {
            int uwproPlayer = i + 1;              // UWM 0|1 -> UWPro 1|2
            var spec = players[i];

            InjectZone(spec, "hand", CardZone.Hand, uwproPlayer, cardByKey, toDeck: false);
            InjectZone(spec, "deck", CardZone.Deck, uwproPlayer, cardByKey, toDeck: true);

            // 【第 ⑩ 轮 / M1】可选的目标候选注入：play（争夺区角色）/ graveyard（墓地角色）。
            // 旧场景没有这两个字段 ⇒ 行为完全不变，保证 4/4 结构基线与 81 张效果基线不受影响。
            InjectBoardZone(spec, "play", "play", uwproPlayer, cardByKey);
            InjectBoardZone(spec, "graveyard", "graveyard", uwproPlayer, cardByKey);

            int assetCount = spec.GetProperty("assets").GetInt32();
            for (int a = 0; a < assetCount; a++)
            {
                // 中性资产：用场景第一张卡的模板承载颜色/领域，但归一化时统一按 assetCardName 处理
                var (uid, _) = cardByKey[_scenario.GetProperty("cards")[0].GetProperty("key").GetString()];
                var card = Create(uid, uwproPlayer);
                _game.ZoneManager.MoveToAsset(card, uwproPlayer);
                _assetUids.Add(card.UID);
                string reference = $"{i}:asset:{a}";
                _refToUid[reference] = card.UID;
                _uidToRef[card.UID] = reference;
            }
        }
        _cardNameByTemplateUid["__ASSET__"] = assetName;
    }

    private void InjectZone(JsonElement spec, string zoneName, CardZone zone, int uwproPlayer,
        Dictionary<string, (string Uid, string Name)> cardByKey, bool toDeck)
    {
        var keys = spec.GetProperty(zoneName).EnumerateArray().Select(x => x.GetString()).ToList();
        var counts = new Dictionary<string, int>();
        for (int n = 0; n < keys.Count; n++)
        {
            string key = keys[n];
            if (!counts.ContainsKey(key)) counts[key] = 0;
            int occurrence = counts[key]++;
            var (uid, _) = cardByKey[key];
            var card = Create(uid, uwproPlayer);
            if (toDeck) _game.ZoneManager.MoveToDeckBottom(card, uwproPlayer);
            else _game.ZoneManager.MoveToHand(card, uwproPlayer);

            // 语义引用与 UWM 侧 export-uwm-trace.mjs 的 semanticRefToKey 完全一致
            int uwmPlayer = uwproPlayer - 1;
            string reference = $"{uwmPlayer}:{zoneName}:{key}:{occurrence}";
            _refToUid[reference] = card.UID;
            _uidToRef[card.UID] = reference;
        }
    }

    /// <summary>
    /// 【第 ⑩ 轮 / M1】把「目标候选卡」注入场上或墓地。
    /// 语义引用格式与 InjectZone 一致：{uwmPlayer}:{zone}:{key}:{occurrence}，
    /// 供 PLAY_CARD 的 args.targets[*].ref 反查 UWPro 实例 UID。
    /// play 区用 AreaManager 的第 0 个地区 UID 作落点（与 UWM 侧 district:0 对齐）。
    /// </summary>
    private void InjectBoardZone(JsonElement spec, string field, string zoneName, int uwproPlayer,
        Dictionary<string, (string Uid, string Name)> cardByKey)
    {
        if (!spec.TryGetProperty(field, out var arr)) return;
        var areaUids = _game.AreaManager.GetOrderedAreaUids();
        string areaUid = areaUids.Count > 0 ? areaUids[0] : "";
        var counts = new Dictionary<string, int>();
        foreach (var item in arr.EnumerateArray())
        {
            string key = item.GetString();
            if (!counts.ContainsKey(key)) counts[key] = 0;
            int occurrence = counts[key]++;
            var (uid, _) = cardByKey[key];
            var card = Create(uid, uwproPlayer);
            if (zoneName == "play") _game.ZoneManager.MoveToArea(card, areaUid, uwproPlayer);
            else _game.ZoneManager.MoveToGraveyard(card, uwproPlayer);

            int uwmPlayer = uwproPlayer - 1;
            string reference = $"{uwmPlayer}:{zoneName}:{key}:{occurrence}";
            _refToUid[reference] = card.UID;
            _uidToRef[card.UID] = reference;
        }
    }

    private CardInstance Create(string templateUid, int ownerId)
    {
        var entry = _index[templateUid];
        var template = ResourceLoader.Load<PlayerCardData>(entry.ResPath);
        if (template == null) throw new Exception("无法加载卡模板: " + entry.ResPath);
        var card = _game.CardManager.CreateCardInstance(template, ownerId);
        _cardNameByTemplateUid[templateUid] = entry.CardName;
        return card;
    }

    private string ApplySemantic(string semantic, JsonElement c)
    {
        if (semantic == "PLAY_CARD")
        {
            var a = c.GetProperty("args");
            int uwmPlayer = a.GetProperty("player").GetInt32();
            string key = a.GetProperty("cardKey").GetString();
            int occurrence = a.GetProperty("occurrence").GetInt32();
            string reference = $"{uwmPlayer}:hand:{key}:{occurrence}";
            if (!_refToUid.TryGetValue(reference, out string uid))
                throw new Exception("场景里找不到卡实例: " + reference);

            // 【第 ⑩ 轮 / M1】可选显式目标：与 UWM 侧 args.targetIds 指向同一张卡 / 同一个地区。
            //   district → targetUid（地区 UID，取自 AreaManager 权威顺序）
            //   card     → targetCardUid（卡实例 UID，由语义引用反查）
            //   society  → targetCardUid（【第 ⑫ 轮】本方秘社实例 UID，CouncilZone 权威读取）
            //   player   → UWPro 由 PlayerTargetPool 确定性锁定敌方（仍无同构参数，如实登记）
            string targetUid = null, targetCardUid = null, targetDesc = "";
            if (a.TryGetProperty("targets", out var targets))
            {
                var areaUids = _game.AreaManager.GetOrderedAreaUids();
                foreach (var t in targets.EnumerateArray())
                {
                    string kind = t.GetProperty("kind").GetString();
                    if (kind == "district")
                    {
                        int idx = t.GetProperty("index").GetInt32();
                        if (idx >= 0 && idx < areaUids.Count) targetUid = areaUids[idx];
                        targetDesc += $" district:{idx}->{targetUid ?? "UNMAPPED"}";
                    }
                    else if (kind == "card")
                    {
                        string r = t.GetProperty("ref").GetString();
                        bool found = _refToUid.TryGetValue(r, out string cuid);
                        if (found) targetCardUid = cuid;
                        targetDesc += $" card:{r}->{(found ? cuid : "UNMAPPED")}";
                    }
                    else if (kind == "society")
                    {
                        int q = t.GetProperty("player").GetInt32();
                        string cuid = _councilUidByUwmPlayer.TryGetValue(q, out var v) ? v : null;
                        if (!string.IsNullOrEmpty(cuid)) targetCardUid = cuid;
                        targetDesc += $" society:{q}->{cuid ?? "UNMAPPED"}";
                    }
                    else targetDesc += $" {kind}(auto:无同构参数)";
                }
            }

            int stackBefore = _game.StackManager.Entries.Count;
            bool ok = _game.PlayerActionService.PlayCard(uwmPlayer + 1, uid, targetUid, targetCardUid);
            return $"PlayCard(player={uwmPlayer + 1}, uid={uid}) ok={ok};{targetDesc} stack {stackBefore} -> {_game.StackManager.Entries.Count}";
        }
        if (semantic == "ACTIVATE")
        {
            // 【第 ⑬ 轮】行动能力驱动路线：卡已入场后发动其「角色/附属激活能力」。
            // 与 UWM 侧 command(s,p,{type:'activate',cardId,actionIndex,targetIds}) 构成同一 (I,C)。
            // 能力从卡面 EffectDataList 的 CharacterActivated / AttachmentActivated 里按 actionIndex 取，
            // 不硬编码卡号；无对应能力即 fail-closed 抛错，绝不静默跳过。
            var a = c.GetProperty("args");
            int uwmPlayer = a.GetProperty("player").GetInt32();
            string key = a.GetProperty("cardKey").GetString();
            int occurrence = a.GetProperty("occurrence").GetInt32();
            int actionIndex = a.TryGetProperty("actionIndex", out var ai) ? ai.GetInt32() : 0;
            string reference = $"{uwmPlayer}:hand:{key}:{occurrence}";
            if (!_refToUid.TryGetValue(reference, out string uid))
                throw new Exception("场景里找不到卡实例: " + reference);
            var source = _game.CardManager.GetInstance(uid);
            if (source == null) throw new Exception("卡实例已不存在: " + uid);
            var abilities = Script.Manager.ActivateEligibility.GetAllActivateAbilities(source);
            if (actionIndex < 0 || actionIndex >= abilities.Count)
                throw new Exception($"激活能力索引越界 {actionIndex}/{abilities.Count}: {key}");
            var data = abilities[actionIndex];

            CardInstance target = null;
            string targetAreaId = null, targetDesc = "";
            int targetPlayerId = -1;
            if (a.TryGetProperty("targets", out var targets))
            {
                var areaUids = _game.AreaManager.GetOrderedAreaUids();
                foreach (var t in targets.EnumerateArray())
                {
                    string kind = t.GetProperty("kind").GetString();
                    if (kind == "card" || kind == "asset")
                    {
                        string r = t.GetProperty("ref").GetString();
                        bool found = _refToUid.TryGetValue(r, out string cuid);
                        if (found) target = _game.CardManager.GetInstance(cuid);
                        targetDesc += $" card:{r}->{(found ? cuid : "UNMAPPED")}";
                    }
                    else if (kind == "society")
                    {
                        int q = t.GetProperty("player").GetInt32();
                        string cuid = _councilUidByUwmPlayer.TryGetValue(q, out var v) ? v : null;
                        if (!string.IsNullOrEmpty(cuid)) target = _game.CardManager.GetInstance(cuid);
                        targetDesc += $" society:{q}->{cuid ?? "UNMAPPED"}";
                    }
                    else if (kind == "district")
                    {
                        int idx = t.GetProperty("index").GetInt32();
                        if (idx >= 0 && idx < areaUids.Count) targetAreaId = areaUids[idx];
                        targetDesc += $" district:{idx}->{targetAreaId ?? "UNMAPPED"}";
                    }
                    else if (kind == "player")
                    {
                        int q = t.GetProperty("player").GetInt32();
                        targetPlayerId = q + 1;
                        targetDesc += $" player:{q}->{targetPlayerId}";
                    }
                    else targetDesc += $" {kind}(auto:无同构参数)";
                }
            }
            int stackBefore = _game.StackManager.Entries.Count;
            bool ok = _game.PlayerActionService.ActivateAbility(source, data, target, targetPlayerId, null, targetAreaId);
            return $"ActivateAbility(player={uwmPlayer + 1}, uid={uid}, actionIndex={actionIndex}) ok={ok};{targetDesc} stack {stackBefore} -> {_game.StackManager.Entries.Count}";
        }
        if (semantic == "RESOLVE_ONE")
        {
            int before = _game.StackManager.Entries.Count;
            // UWPro 的 ResolveStackTop() 是 private，由双方连续让过触发（TurnManager.Pass x2）；
            // 这与 UWM 侧两次 pass 是同一驱动模型，不是 ResolveStackOnce 差异。
            for (int i = 0; i < 2; i++)
                _game.TurnManager.Pass(_game.TurnManager.PriorityPlayerId);
            return $"Pass x2; stack {before} -> {_game.StackManager.Entries.Count}; phase={_game.TurnManager.CurrentPhase}";
        }
        if (semantic == "RESOLVE_ALL")
        {
            // 【第 ⑨ 轮】只把堆叠清空，**不推进阶段**。
            // SETTLE_TO_IDLE 会一路推到下一阶段（含清理期洗牌），而 UWM 侧同名命令不推进阶段
            // ⇒ 驱动不对称会伪造出「牌库顺序不同」的假差异（JC007/JC026 踩过）。
            int before = _game.StackManager.Entries.Count;
            int passes = 0;
            while (passes < 20 && _game.StackManager.Entries.Count > 0)
            {
                _game.TurnManager.Pass(_game.TurnManager.PriorityPlayerId);
                passes++;
            }
            return $"passes={passes}; stack {before} -> {_game.StackManager.Entries.Count}; phase={_game.TurnManager.CurrentPhase}（不推进阶段）";
        }
        if (semantic == "SETTLE_TO_IDLE")
        {
            var phaseBefore = _game.TurnManager.CurrentPhase;
            int passes = 0, maxPasses = 20;
            while (passes < maxPasses && _game.StackManager.Entries.Count > 0)
            {
                _game.TurnManager.Pass(_game.TurnManager.PriorityPlayerId);
                passes++;
            }
            int advance = 0;
            while (advance < 8 && _game.TurnManager.CurrentPhase == phaseBefore)
            {
                _game.TurnManager.Pass(_game.TurnManager.PriorityPlayerId);
                advance++;
                passes++;
            }
            return $"passes={passes}; phase {phaseBefore} -> {_game.TurnManager.CurrentPhase}; stack={_game.StackManager.Entries.Count}";
        }
        if (semantic == "TRIGGER_CHOICE")
        {
            // 【第 ㉑ 轮 / A】选择输入已在 PLAY_CARD 的触发排序窗口注入；此处只做 fail-closed 校验：
            // 若该输入根本没匹配到任何可选触发，命令必须标失败，绝不静默把「没驱动」当成「同构」。
            if (_choiceCursor >= _scriptedChoices.Count)
                throw new Exception("TRIGGER_CHOICE 命令与预扫数量不符");
            var ch = _scriptedChoices[_choiceCursor++];
            ch.Reported = true;
            if (!ch.Matched)
                throw new Exception($"TRIGGER_CHOICE 未在触发排序窗口被消费（{ch.CardKey} fire={ch.Fire}）"
                    + "：场景没有对应的可选触发，fail-closed 不静默通过");
            return $"TRIGGER_CHOICE {ch.CardKey} fire={ch.Fire} 已由 ScriptedTriggerView 注入：{ch.Applied}";
        }
        throw new Exception("未知语义命令 " + semantic);
    }

    private void Capture(string sp, string ao, string when, bool failed = false)
    {
        var snap = _game.BuildSnapshot();
        if (snap == null) throw new Exception("BuildSnapshot() 返回 null（未 InitializeAll？）");
        string raw = SnapshotSerializer.Serialize(snap);
        _samples.Add(new Sample
        {
            Sp = sp, Ao = ao, When = when, RawJson = raw,
            Digest = Fnv1a(raw), Failed = failed,
            PassRecord = ReadPassRecord(),
            PendingInputPresent = snap.PendingInput != null,
        });
    }

    /// <summary>
    /// CR-07 W1：只读反射取本窗口已让过的玩家，折算 UWPro 1|2 -&gt; UWM 0|1。
    /// GameSnapshot 不导出该字段（TurnManager._passedPlayers 为 private），
    /// 这里不修改引擎状态、不改既有源码，仅补投影可观测性。
    /// </summary>
    private int[] ReadPassRecord()
    {
        var field = typeof(global::TurnManager).GetField("_passedPlayers",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (field?.GetValue(_game.TurnManager) is IEnumerable<int> ids)
            return ids.Select(id => id - 1).Where(id => id == 0 || id == 1)
                .OrderBy(id => id).ToArray();
        return Array.Empty<int>();
    }

    private static string Fnv1a(string text)
    {
        uint h = 0x811c9dc5;
        foreach (char ch in text)
        {
            h ^= ch;
            h *= 0x01000193;
        }
        return h.ToString("x8");
    }

    private void WriteOutput()
    {
        var samples = new JsonArray();
        foreach (var s in _samples)
        {
            // xEquiv* 是本导出器补出的投影字段，不属于 GameSnapshot 原生 schema；
            // rawDigest 仍是注入前 SnapshotSerializer 原始 JSON 的摘要。
            var node = JsonNode.Parse(s.RawJson) ?? new JsonObject();
            var pass = new JsonArray();
            foreach (var id in s.PassRecord ?? Array.Empty<int>()) pass.Add(JsonValue.Create(id));
            node["xEquivPassRecord"] = pass;
            node["xEquivPendingInputPresent"] = JsonValue.Create(s.PendingInputPresent);
            samples.Add(new JsonObject
            {
                ["sp"] = s.Sp,
                ["ao"] = s.Ao,
                ["when"] = s.When,
                ["failed"] = s.Failed,
                ["rawDigest"] = s.Digest,
                ["rawSnapshot"] = node,
            });
        }
        var cmds = new JsonArray();
        foreach (var c in _commands)
        {
            cmds.Add(new JsonObject
            {
                ["semantic"] = c.Semantic, ["ao"] = c.Ao, ["sp"] = c.Sp,
                ["failed"] = c.Failed, ["detail"] = c.Detail,
            });
        }
        JsonObject RefMap()
        {
            var o = new JsonObject();
            foreach (var kv in _refToUid.OrderBy(x => x.Key)) o[kv.Key] = kv.Value;
            return o;
        }
        JsonObject NameMap()
        {
            var o = new JsonObject();
            foreach (var kv in _cardNameByTemplateUid.OrderBy(x => x.Key)) o[kv.Key] = kv.Value;
            return o;
        }
        var assets = new JsonArray();
        foreach (var u in _assetUids) assets.Add(u);

        var root = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["side"] = "UWPro",
            ["scenario"] = _scenario.GetProperty("name").GetString(),
            ["projectedBy"] = "Script/Tools/EquivalenceProjectionRunner.cs (GameInitializer.BuildSnapshot + SnapshotSerializer)",
            ["generatedAt"] = "2026-11-06",
            ["baseline"] = new JsonObject { ["l0"] = "18 章规则书（UWPro 文档/规则书）" },
            ["samplingPoints"] = samples,
            ["commandFlowC"] = cmds,
            ["errors"] = new JsonArray(_errors.Select(e => (JsonNode)JsonValue.Create(e)).ToArray()),
            ["normalizationHints"] = new JsonObject
            {
                ["semanticRefToUid"] = RefMap(),
                ["cardNameByTemplateUid"] = NameMap(),
                ["assetInstanceUids"] = assets,
                ["playerIdMapping"] = "UWPro 1|2 -> UWM 0|1（按 projection-schema.normalization）",
                ["zoneMapping"] = "CardZone(Hand/Deck/Graveyard/CouncilZone/AssetZone/ScoreZone/AreaZone/Stack/AttachedZone/SealedZone/Exiled) -> UWM zone",
                ["pendingInput"] = "BuildSnapshot() 不填 PendingInput（联机层附加）；headless 下恒为 null，属 uncovered",
                ["xEquivPassRecord"] = "CR-07 W1：只读反射 TurnManager._passedPlayers（private，不修改引擎），折算 1|2 -> 0|1 后写入各 rawSnapshot.xEquivPassRecord",
                ["xEquivPendingInputPresent"] = "CR-07 W2：各 rawSnapshot.xEquivPendingInputPresent 标记 BuildSnapshot() 是否带出 ChoiceRequest；当前场景恒 false",
            },
            ["honestBoundary"] = "只导出 UWPro 侧原始快照；P1 == P2 判定在 UWM 侧 compare-projections.mjs。",
        };
        // 【第 ㉑ 轮 / A】只在场景含 TRIGGER_CHOICE 时追加追溯字段；
        // 既有场景一个字段都不多 ⇒ 4/4 结构基线与四链既有产物逐字节不变。
        if (_scriptedChoices.Count > 0)
        {
            root["normalizationHints"].AsObject()["triggerChoice"] =
                "CR-45：TRIGGER_CHOICE 由 ScriptedTriggerView 在触发排序窗口消费（fire=false 不入堆叠 / "
                + "fire=true 预选 SelectedTargetUid）；UWM 侧同 args 在 deathContinuation.choice 消费，"
                + "两侧选择窗口时序不同，只保证决策输入与最终结算结果可比";
            var applied = new JsonArray();
            foreach (var ch in _scriptedChoices)
            {
                applied.Add(new JsonObject
                {
                    ["sourceRef"] = ch.SourceRef,
                    ["event"] = ch.Event ?? "",
                    ["fire"] = ch.Fire,
                    ["targetRefs"] = string.Join(",", ch.TargetRefs),
                    ["matched"] = ch.Matched,
                    ["reported"] = ch.Reported,
                    ["applied"] = ch.Applied ?? "",
                });
            }
            root["xEquivTriggerChoices"] = applied;
        }
        var options = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(OutPath, root.ToJsonString(options), new UTF8Encoding(false));
    }
}
