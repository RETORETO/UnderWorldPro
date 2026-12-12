using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【A2 收尾·真实卡的行为用例】用**真实卡模板 + 真实引擎 + 真实网关**跑一张卡的决策窗，
    /// 检验 `ChoiceSpec` 里的声明是不是事实，而不是纸面判读。
    ///
    /// 与 `ChoiceLifecycleTests` 的分工：
    ///   · 那个套件验**机制**（合成请求，面板开/关/回包到达服务端）；
    ///   · 本套件验**内容**（这张卡在什么时机、问什么、问几次）。
    /// 与 `ChoiceSpecAuditTests` 的分工：那个静态比对声明与卡数据的一致性，本套件让卡**真的跑一遍**。
    ///
    /// 装配口径（与 `CouncilEffectBatch2Tests` 一致）：`GameInitializer.InitializeAll()` 起真实对局
    /// （含 `AllEffects.RegisterAll()`），再 `SetInputGateway(ChoiceProbe)` ——
    /// 这是把"引擎问玩家"接到可观测通道上的唯一入口（`HasGateway` 为真时走异步路径，
    /// 与联机服务端完全同构）。
    ///
    /// `ChoiceProbe` 自答：回包是已完成的 `Task`，因此 `await` 链**同步跑完**，
    /// 用例无需 pump 帧就可能观察到全部请求；个别路径若仍留异步尾巴，用 `PumpUntil` 兜底。
    /// </summary>
    public class JCRealCardChoiceTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";

        // ==================== 装配 ====================

        private static PlayerCardData LoadJc(string file)
        {
            var data = ResourceLoader.Load<PlayerCardData>(JcDir + file + ".tres");
            Assert.IsNotNull(data, $"应能加载真实卡模板 {file}");
            return data;
        }

        private static GameInitializer NewGame(out List<string> areaUids, int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261029 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            areaUids = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areaUids.Count >= areas, $"应建立 {areas} 个地区（实际 {areaUids.Count}）");
            return game;
        }

        /// <summary>真实卡放入争夺区（触发 EnterTrigger 的唯一正规入口）。</summary>
        private static CardInstance PutOnField(GameInitializer game, PlayerCardData tmpl, int pid, string areaUid)
        {
            var inst = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToArea(inst, areaUid, pid);
            return inst;
        }

        /// <summary>自答：排序窗全收，选目标取第一个合法候选，预测置顶前两张，其余一律取消（fail-closed，绝不挂死）。</summary>
        private static ChoiceResult AutoAnswer(ChoiceRequest req)
        {
            var res = new ChoiceResult { RequestId = req.RequestId };
            switch (req.RequestKind)
            {
                case ChoiceRequest.Kind.SelectTriggerOrder:
                    for (int i = 0; i < req.OptionUids.Count; i++) res.SelectedIndices.Add(i);
                    break;
                case ChoiceRequest.Kind.SelectTarget:
                case ChoiceRequest.Kind.SelectHandCard:
                    res.SelectedUid = req.OptionUids.Count > 0 ? req.OptionUids[0] : null;
                    if (string.IsNullOrEmpty(res.SelectedUid)) res.Cancelled = true;
                    break;
                case ChoiceRequest.Kind.Prediction:
                    // 置顶前两张；未列出的由服务端按原序置底（`PredictionRule` 既有口径）
                    for (int i = 0; i < req.OptionUids.Count && i < 2; i++) res.SelectedUids.Add(req.OptionUids[i]);
                    break;
                case ChoiceRequest.Kind.NumberInput:
                    res.SelectedAmounts.Add(req.NumberDefault);
                    break;
                default:
                    res.Cancelled = true;
                    break;
            }
            return res;
        }

        private static ChoiceProbe AttachProbe(GameInitializer game, IInputGateway inner = null)
        {
            var probe = inner == null
                ? new ChoiceProbe(null, game.EffectEngine) { Answer = AutoAnswer }
                : new ChoiceProbe(inner, game.EffectEngine);
            game.SetInputGateway(probe);
            return probe;
        }

        // ==================== JC004 力场法师 ====================

        /// <summary>
        /// JC004：卡文「进场触发：选择本地区的目标角色」。
        ///
        /// 两层断言：
        ///  1. **实现形态**：进场触发的窗序列是〔触发排序窗 → 入栈前选目标〕，
        ///     且选目标请求能归因回 JC004 的 `EnterTrigger` 效果；
        ///  2. **声明与事实一致**：`ChoiceSpecs` 里对 JC004 的三行期望能通过 `Verify`。
        /// </summary>
        public void TestJC004_EnterTrigger_AsksLocalTargetAndAttributable()
        {
            var game = NewGame(out var areas);
            var probe = AttachProbe(game);

            PutOnField(game, LoadJc("JC004_lichangfashi"), 1, areas[0]);

            GD.Print($"[JC004·探针] {probe}");

            // —— 形态：先排序窗，再选目标（这就是"进场触发"在联机下的样子） ——
            Assert.IsTrue(probe.Records.Count == 2,
                $"进场触发应产生 2 个请求〔排序窗 + 选目标〕（实际 {probe.Records.Count} 个：{probe}）");
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, probe.Records[0].Kind,
                "第一个请求应是触发排序窗（触发被收集后才可能结算）");
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, probe.Records[1].Kind,
                "第二个请求应是选目标");

            // —— 归因：这个选目标必须指回 JC004 的那条进场效果 ——
            var rec = probe.Records[1];
            Assert.IsFalse(rec.Resolving,
                "JC004 的选目标发生在**入堆栈之前**（TurnManager 发起），不在效果结算深度内——这是实现事实，不是缺陷");
            Assert.AreEqual(ChoicePhase.TurnManager, rec.Phase,
                "发起方应是 TurnManager 的阶段编排（与 JC104 的结算内窗形成对照）");
            Assert.IsTrue(rec.EffectId == "JC004_1_TapOrBounceLocalCharacter",
                $"请求应归因到 JC004_1_TapOrBounceLocalCharacter（实际 {rec.EffectId ?? "null"}；"
                + $"请求自带来源={rec.RequestSourceUid ?? "null"}）");
            Assert.IsTrue(rec.Timing == Script.Data.Effects.EffectTiming.EnterTrigger,
                $"时机应为 EnterTrigger（实际 {rec.Timing?.ToString() ?? "null"}）");
            Assert.IsTrue(rec.ForceChoice, "选目标不可取消（卡文没写「你可以」）");

            // —— 声明与事实一致 ——
            ChoiceSpecAssert.Verify(probe, "JC004");
        }

        // ==================== JC104 占卜师 ====================

        /// <summary>
        /// JC104：卡文「进场触发：预测3」。
        ///
        /// 与 JC004 的对照价值：JC004 的窗在**入堆栈之前**（`PreStack`），JC104 的预测窗在**结算内部**
        /// （`Resolving`）。两种阶段必须区分开——否则"时机对不对"会被实现位置带偏（见 `ChoicePhase` 注释）。
        /// </summary>
        [Scenario("SCN-JC104-PREDICT")]
        public void TestJC104_EnterTrigger_PredictWindowIsInsideResolution()
        {
            var game = NewGame(out var areas);
            var probe = AttachProbe(game);

            game.ZoneManager.MoveToDeckTop(MakeProbeCard(game, "T_jc104_1", 1), 1);
            PutOnField(game, LoadJc("JC104_zhanbushi"), 1, areas[0]);

            // 触发只负责"入堆叠"，预测发生在**结算**时 ⇒ 必须把堆叠推完才会问玩家
            ResolveAll(game);

            GD.Print($"[JC104·探针] {probe}");

            var predict = probe.Records.FindAll(r => r.Kind == ChoiceRequest.Kind.Prediction);
            Assert.IsTrue(predict.Count == 1,
                $"预测3 应恰好产生 1 个 Prediction 请求（实际 {predict.Count} 个：{probe}）");

            var rec = predict[0];
            Assert.IsTrue(rec.Resolving,
                "预测窗应在效果结算内部发起（`Predict` 动词在 `ResolveEffect` 调用栈内）");
            Assert.AreEqual(ChoicePhase.EffectEngine, rec.Phase,
                "发起方应是 EffectEngine（与 JC004 的入栈前选目标形成对照）");
            Assert.IsTrue(rec.EffectId == "JC104_1_Predict3",
                $"应归因到 JC104_1_Predict3（实际 {rec.EffectId ?? "null"}）");
            Assert.IsTrue(rec.Timing == Script.Data.Effects.EffectTiming.EnterTrigger,
                $"时机应为 EnterTrigger（实际 {rec.Timing?.ToString() ?? "null"}）");
            Assert.IsTrue(rec.ForceChoice, "预测分配窗不可取消（服务端按「原序留顶」兜底，但不许关窗走人）");

            ChoiceSpecAssert.Verify(probe, "JC104");
        }

        // ==================== JC083 睿智的斯芬克司 ====================

        /// <summary>
        /// JC083：卡文「准备步骤触发：选择一个数字，然后展示你牌库顶的一张牌……」。
        ///
        /// 三种形态里的第三种：**非触发链的时机**（准备步骤，而不是进场），且它是"玩家给数字"而非"选卡"。
        /// 顺带守住一条前端前提：请求必须**自报来源卡**，否则客户端只能显示裸的"请选择一个数字"，
        /// 玩家不知道是哪张卡在问（本次为此给数值窗补了 `SourceUid`）。
        /// </summary>
        public void TestJC083_TurnStart_NumberInputAttributable()
        {
            var game = NewGame(out var areas, 1);
            // 数值窗以外的请求交给既有确定桩（回合流程里种类多，自答容易漏）
            var inner = new AutoAnswerGateway { NumberAnswer = 3 };
            var probe = AttachProbe(game, inner);

            // 牌库顶放一张印刷费用＝将选择的数字（3）的牌 ⇒ 结算后应进手牌
            var top = MakeProbeCard(game, "T_jc083_top", 1, cost: 3);
            game.ZoneManager.MoveToDeckTop(top, 1);

            var sphinx = PutOnField(game, LoadJc("JC083_ruizhidesifenkesi"), 1, areas[0]);
            Assert.AreEqual(CardZone.AreaZone, sphinx.CurrentZone, "前置：斯芬克司应在争夺区");

            // `StartMatch` 已跑过第一回合准备步骤（那时本卡不在场）⇒ 进入下一回合才会收集它
            game.TurnManager.NextTurn();
            for (int i = 0; i < 200 && probe.Records.TrueForAll(r => r.Kind != ChoiceRequest.Kind.NumberInput); i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            GD.Print($"[JC083·探针] {probe}");

            var numbers = probe.Records.FindAll(r => r.Kind == ChoiceRequest.Kind.NumberInput);
            Assert.IsTrue(numbers.Count > 0,
                $"准备步骤应下发数值输入窗（实际 0 个：{probe}；阶段={game.TurnManager.CurrentPhase} 回合={game.TurnManager.TurnCount}）");

            var mine = numbers.Find(r => r.EffectId == "JC083_A_GuessTopDeckCost");
            Assert.IsTrue(mine != null,
                $"数值窗应归因到 JC083_A_GuessTopDeckCost（实际：{string.Join(" | ", numbers)}）");
            Assert.IsTrue(mine.SourceUid == "JC083_ruizhidesifenkesi",
                $"归因应指回模板 UID JC083_ruizhidesifenkesi（实际 {mine.SourceUid ?? "null"}）");
            // 请求**自报来源**：这是前端能显示"JC083 在问你"的唯一依据。
            // 引擎归因（`DebugCurrentSourceUid`）只服务于测试，客户端拿不到；
            // 没有这一项，客户端只能显示一句裸的"请选择一个数字"。
            Assert.IsTrue(mine.RequestSourceUid == "JC083_ruizhidesifenkesi",
                $"数值窗请求应自带来源卡 UID（实际 {mine.RequestSourceUid ?? "null"}）");
            Assert.IsTrue(mine.Resolving,
                "数值窗在 `ResolveEffect` 调用栈内发出（`_ = AskPlayerValueViaGatewayAsync(...)` 会同步跑到第一个 await）");
            Assert.IsTrue(mine.Timing == Script.Data.Effects.EffectTiming.OnTurnStarted,
                $"时机应为 OnTurnStarted（实际 {mine.Timing?.ToString() ?? "null"}）");
            Assert.AreEqual(ChoicePhase.EffectEngine, mine.Phase,
                "数值窗由引擎发起（与 TurnManager 的阶段编排区分）");

            ChoiceSpecAssert.Verify(probe, "JC083");
        }

        // ==================== JC119 守秘人：同卡两条效果的归因 ====================

        /// <summary>
        /// JC119 是**同卡两条效果**（现身触发 + 死亡触发）的典型，而且两条下发的是**同一个 `Kind`**
        /// （`SelectHandCard`）——卡相同、窗相同，唯一能区分二者的是 `EffectId`。
        ///
        /// 这个用例守两件事：
        ///  1. **发起方自报生效**：两条请求的 `RequestSourceEffectId` 都非空（2026-10-29 协议新增）；
        ///  2. **归因分得清**：两条记录分别指回各自的 `EffectData`。
        ///
        /// 在此之前 `ChoiceProbe.ResolveFromTemplate` 对同卡多效果**一律拒绝归因**（只在 `list.Count == 1` 时认），
        /// 于是 JC119_2 只能长期标"Kind 待确认"——不是没实现，是看不见。
        /// </summary>
        public void TestJC119_同卡两条效果各自归因到具体哪条()
        {
            var game = NewGame(out var areas);
            var probe = AttachProbe(game);
            var keeper = PutOnField(game, LoadJc("JC119_shoumiren"), 1, areas[0]);

            // 两张手牌当封印候选（探针牌：无效果、不产生额外请求）
            for (int i = 0; i < 2; i++)
                game.ZoneManager.MoveToHand(MakeProbeCard(game, $"T_jc119_hand{i}", 1), 1);

            var e1 = FindEffect(keeper.PlayerTemplate, "JC119_1_SealHandFaceDown");
            var e2 = FindEffect(keeper.PlayerTemplate, "JC119_2_RevealSealedAndFreePlayOne");
            Assert.IsNotNull(e1, "JC119 应有『现身触发：封一张手牌』");
            Assert.IsNotNull(e2, "JC119 应有『死亡触发：免费打出一张封印牌』");

            // ---------- ① 现身触发：封哪张手牌 ----------
            game.EffectEngine.ResolveEffect(e1, keeper, null);
            var sealRecs = probe.Records.FindAll(r => r.Kind == ChoiceRequest.Kind.SelectHandCard);
            Assert.IsTrue(sealRecs.Count == 1,
                $"现身触发应问 1 次「封哪张手牌」（实际 {sealRecs.Count} 次：{probe}）");
            Assert.IsTrue(sealRecs[0].RequestSourceEffectId == "JC119_1_SealHandFaceDown",
                $"请求必须自报效果 UID（实际 {sealRecs[0].RequestSourceEffectId ?? "null"}）——"
                + "这是同卡多效果能被归因的唯一依据");
            Assert.IsTrue(sealRecs[0].EffectId == "JC119_1_SealHandFaceDown",
                $"应归因到现身触发（实际 {sealRecs[0].EffectId ?? "null"}）");

            // ---------- ② 守秘人死亡 → 封印牌回手 → 死亡触发：免费打出哪一张 ----------
            game.CardManager.DestroyInstance(keeper);
            game.EffectEngine.ResolveEffect(e2, keeper, null);

            var all = probe.Records.FindAll(r => r.Kind == ChoiceRequest.Kind.SelectHandCard);
            var death = all.Find(r => r.EffectId == "JC119_2_RevealSealedAndFreePlayOne");
            Assert.IsTrue(death != null,
                $"死亡触发的选牌必须归因到 JC119_2（实际：{probe}）");
            Assert.IsTrue(death.RequestSourceEffectId == "JC119_2_RevealSealedAndFreePlayOne",
                $"请求必须自报死亡触发的效果 UID（实际 {death.RequestSourceEffectId ?? "null"}）");
            Assert.IsFalse(death.ForceChoice, "卡文「你可以…」⇒ 可以放弃（不打任何一张）");

            // 两条记录必须是**不同**的效果，而不是都落到同一条上（否则"分得清"是假象）
            Assert.IsTrue(sealRecs[0].EffectId != death.EffectId,
                "现身触发与死亡触发必须是两条不同的效果，归因不得混同");

            // ---------- 声明与事实一致 ----------
            ChoiceSpecAssert.Verify(probe, "JC119");
        }

        // ==================== JC124 尼古拉斯·勒梅：构筑级触发不弹窗 ====================

        /// <summary>
        /// JC124② 是**构筑级强制触发**（`DeckLevelRegistration`）：具有哲人石标志的角色死亡时回场。
        /// 回场对象＝触发上下文卡（刚死亡的角色），**全程不问玩家** ⇒ 不该有任何决策请求。
        ///
        /// 这条用例存在的原因：`ChoiceSpec` 里原先给它列了一条期望（Kind 待确认），
        /// 与该条自己的 Note「不询问玩家，故无可选窗」直接矛盾——列了期望但实际没有请求，
        /// `Verify` 会以「缺少声明的决策窗」判失败。声明已删，这里用行为把它钉住。
        /// </summary>
        public void TestJC124_构筑级回场触发不询问玩家()
        {
            var game = NewGame(out var areas);
            var probe = AttachProbe(game);
            var lemei = PutOnField(game, LoadJc("JC124_nigulasileimei"), 1, areas[0]);

            var e2 = FindEffect(lemei.PlayerTemplate, "JC124_2_ReturnPhilosopherStoneDeadToField");
            Assert.IsNotNull(e2, "JC124 应有『哲人石标志角色死亡 → 移回场上』的构筑级触发");
            Assert.IsTrue(e2.DeckLevelRegistration, "前置：该条为构筑级登记");
            Assert.IsFalse(e2.Target.NeedsSelection, "前置：不选目标（回场对象＝触发上下文卡）");

            game.EffectEngine.ResolveEffect(e2, lemei, null);

            Assert.AreEqual(0, probe.Records.Count,
                $"构筑级回场触发全程不应询问玩家（实际 {probe.Records.Count} 个请求：{probe}）");
        }

        // ==================== 探针契约：自报优先 ====================

        /// <summary>
        /// 探针的**自报优先**契约（白盒，不依赖某张卡在运行时的行为）。
        ///
        /// 为什么必须单独测这一层：真实卡用例里 `ResolveEffect` 是直接驱动的 ⇒ 请求在结算深度内发出 ⇒
        /// 探针走 `DebugIsResolving` 分支，**根本走不到自报分支**。
        /// （实测：把自报分支关掉，JC119 那两条用例仍全绿 —— 典型的假绿。）
        ///
        /// 而自报存在的理由恰恰是它覆盖的两种场景：
        ///  ① `TurnManager` 入栈前（`SourceUid` 是**实例** UID，反查只能靠"卡内只有一条效果"猜，多效果必瞎）；
        ///  ② 挂起续算（结算深度已退出）。
        /// 这两类目前没有"同卡 ≥2 条效果"的真实卡可以驱动，所以用合成请求把契约单独钉住。
        /// </summary>
        public void TestProbe_自报效果优先_且同卡多效果不瞎猜()
        {
            var game = NewGame(out _);
            var probe = AttachProbe(game);
            var inst = game.CardManager.CreateCardInstance(LoadJc("JC119_shoumiren"), 1);

            // ---------- ① 自报：采信 + 按该效果补时机 + 实例 UID 换模板 UID ----------
            probe.RequestChoice(1, new ChoiceRequest
            {
                RequestId = "R_self_report",
                PlayerId = 1,
                RequestKind = ChoiceRequest.Kind.SelectHandCard,
                SourceUid = inst.UID,
                SourceEffectId = "JC119_2_RevealSealedAndFreePlayOne",
                Prompt = "自报效果",
            });

            var rec = probe.Records.Find(r => r.RequestId == "R_self_report");
            Assert.IsTrue(rec != null, "自报请求应被记录");
            Assert.IsTrue(rec.EffectId == "JC119_2_RevealSealedAndFreePlayOne",
                $"探针必须采信自报的 EffectId（实际 {rec.EffectId ?? "null"}）");
            Assert.IsTrue(rec.RequestSourceEffectId == "JC119_2_RevealSealedAndFreePlayOne",
                "原样值也要留档（区分「实现给不出」与「根本没有」）");
            Assert.IsTrue(rec.SourceUid == "JC119_shoumiren",
                $"实例 UID 应换成模板 UID（归因口径；实际 {rec.SourceUid ?? "null"}）");
            Assert.IsTrue(rec.Timing == Script.Data.Effects.EffectTiming.OnCardDied,
                $"应能从卡数据查到该效果的时机（实际 {rec.Timing?.ToString() ?? "null"}）");
            Assert.AreEqual(ChoicePhase.TurnManager, rec.Phase,
                "引擎此刻没在结算这条效果 ⇒ 判为阶段编排（不能因为自报就硬塞成引擎发起）");

            // ---------- ② 不自报：同卡 2 条效果 ⇒ **拒绝猜** ----------
            probe.RequestChoice(1, new ChoiceRequest
            {
                RequestId = "R_no_report",
                PlayerId = 1,
                RequestKind = ChoiceRequest.Kind.SelectHandCard,
                SourceUid = inst.UID,
                Prompt = "无自报",
            });

            var rec2 = probe.Records.Find(r => r.RequestId == "R_no_report");
            Assert.IsTrue(rec2 != null, "无自报请求也应被记录");
            Assert.IsTrue(rec2.EffectId == null,
                $"卡内 2 条效果且请求未自报 ⇒ 必须留空而不是猜一条（实际 {rec2.EffectId ?? "null"}）");
        }

        // ==================== 工具 ====================

        /// <summary>按 `EffectId` 取卡模板里的某条效果（找不到 → null）。</summary>
        private static Script.Data.Effects.EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>连续让过直到堆叠清空（触发只负责入栈，结算要靠这步推进）。</summary>
        private static void ResolveAll(GameInitializer game)
        {
            for (int i = 0; i < 60 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>构造一张"无效果、指定印刷费用"的探针牌（牌库占位用，不触发任何东西）。</summary>
        private static CardInstance MakeProbeCard(GameInitializer game, string uid, int pid, int cost = 1)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = Script.Enums.CardCategory.Character,
                Defense = 1,
            };
            tmpl._effectsInjected = true;   // 不注册效果：避免引擎按卡号注入空效果表
            return game.CardManager.CreateCardInstance(tmpl, pid);
        }
    }
}
