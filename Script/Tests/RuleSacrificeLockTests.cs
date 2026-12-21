using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【SYS-01·2026-11-25·规则牺牲持锁】领袖／道途／独有 三条规则共用
    /// `RuleSacrificeScheduler` 之后的端到端回归。
    ///
    /// 锁定的口径（方案 §实施工作 1–3）：
    ///  ① **持锁范围**：选择前快照 → 请求等待 → 回包复检 → 牺牲 → 重复收敛 → 状态提交，
    ///     全在同**一个原子段**内；只有最外层释放时才解锁并一次性派出触发（不再"只有等待期持锁"）。
    ///  ② **单请求**：三条规则共用一个收敛循环，同一时刻只挂一个有效选择请求；同一操作多轮必选串行。
    ///  ③ **权威复检**：每轮重算候选（控制者／区域／身份／规则），叠版本与请求归属校验；
    ///     取消／非法／陈旧回包走既有确定性兜底；冲突消失即停止；换局后迟到回包不落地。
    ///  ④ **顺序**：最后一次快照早于首个排序请求；即使没有触发可排序，也发布可恢复正常输入的最终投影。
    ///
    /// 真实卡（JC010／JC034／WM027／LC030）走端到端；探针只用于**逼出可观测的触发与原子边界**
    /// （真实卡的进场/死亡触发不可控），不用它代替规则语义。
    /// </summary>
    public class RuleSacrificeLockTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string WmDir = "res://Cards/Data/PlayerCards/WM/";
        private const string LcDir = "res://Cards/Data/PlayerCards/LC/";

        // ==================== 装配 ====================

        private static GameInitializer NewGame()
        {
            var g = new GameInitializer { DebugSeed = 20261125 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(2);
            return g;
        }

        private static string Area(GameInitializer g, int index = 0)
            => g.AreaManager.GetOrderedAreaUids()[index];

        private static PlayerCardData LoadAt(string dir, string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var t = Godot.ResourceLoader.Load<PlayerCardData>(dir + fileName + ".tres");
            Assert.IsNotNull(t, $"{fileName} 模板应可加载");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static CardInstance OnField(GameInitializer g, PlayerCardData t, int pid, int areaIndex = 0)
        {
            var c = g.CardManager.CreateCardInstance(t, pid);
            g.ZoneManager.MoveToArea(c, Area(g, areaIndex), pid);
            return c;
        }

        /// <summary>以**暗藏者（背面朝上）**状态进入争夺区（与"派遣暗藏者"同序：先翻面、再移动）。</summary>
        private static CardInstance OnFieldCovert(GameInitializer g, PlayerCardData t, int pid, int areaIndex = 0)
        {
            var c = g.CardManager.CreateCardInstance(t, pid);
            c.SetCovert(true);
            g.ZoneManager.MoveToArea(c, Area(g, areaIndex), pid);
            return c;
        }

        private static CardInstance AttachToCouncil(GameInitializer g, PlayerCardData t, int pid)
        {
            var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, pid);
            Assert.IsTrue(council != null && council.Count > 0, "前置：该玩家有秘社实例");
            var host = council[0];
            var c = g.CardManager.CreateCardInstance(t, pid);
            c.IsAttached = true;
            c.AttachedTo = host;
            host.AttachedCards.Add(c);
            g.ZoneManager.MoveToAttachedZone(c, "", pid);
            return c;
        }

        /// <summary>探针：角色 + 可选【领袖】授予 + 可选独有身份 + 可选无副作用的触发效果。</summary>
        private static PlayerCardData Probe(string uid, string unique = null, bool leader = false,
            EffectTiming? timing = null, string subCategory = null,
            CardCategory category = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0, Defense = 5,
                CategoryFlag = category, UniqueField = unique,
            };
            if (subCategory != null) t.SubCategories.Add(subCategory);
            if (leader)
            {
                var grant = KeywordEffects.Leader();
                grant.EffectId = uid + "_leader";
                t.EffectDataList.Add(grant);
            }
            if (timing.HasValue)
            {
                t.EffectDataList.Add(new EffectData
                {
                    EffectId = uid + "_noop",
                    Timing = timing.Value,
                    Target = new TargetSpec { NeedsSelection = false },
                    Actions = new Array<EffectAction>(),      // 空动作：只验证"收集/排序"，不产生局面副作用
                    // 死亡触发限定"本卡自己死"：否则一张卡死亡会让场上每张探针各收一条，条数无法断言。
                    EventCardMustBeSelf = timing.Value == EffectTiming.OnCardDied,
                });
            }
            t._effectsInjected = true;
            return t;
        }

        /// <summary>0 费响应型事务卡（用于验证"持锁期间出牌被拒"）。</summary>
        private static CardInstance PlayableInHand(GameInitializer g, int pid, string uid)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针事务_" + uid, Cost = 0, Defense = -1,
                CategoryFlag = CardCategory.Sorcery,
            };
            t.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_e", Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response, Cost = 0, Duration = "瞬时",
            });
            t._effectsInjected = true;
            var inst = g.CardManager.CreateCardInstance(t, pid);
            g.ZoneManager.MoveToHand(inst, pid);
            return inst;
        }

        /// <summary>给该玩家一张资产（费用/忠诚来源），避免真实卡"忠诚需求不满足"。</summary>
        private static void ProvideAsset(GameInitializer g, int pid, CardColor color)
        {
            var t = new PlayerCardData
            {
                UID = $"T_rs_asset_{pid}_{color}", CardName = "探针资产", Cost = 0, Defense = -1,
                CategoryFlag = CardCategory.Attachment,
            };
            t.Colors.Add(color);
            t._effectsInjected = true;
            g.ZoneManager.MoveToAsset(g.CardManager.CreateCardInstance(t, pid), pid);
        }

        // ==================== 可控网关 ====================

        /// <summary>
        /// 规则牺牲用的网关：`SelectTarget` 默认**挂起**（用例显式回答＝"玩家点了"），
        /// `SelectTriggerOrder` 立即全选入栈，并在回包瞬间回调观测点（用于断言"排序在牺牲之后"）。
        /// </summary>
        private sealed class SacGateway : IInputGateway
        {
            private sealed class Pending
            {
                public ChoiceRequest Req;
                public TaskCompletionSource<ChoiceResult> Tcs;
            }

            public readonly List<ChoiceRequest> Requests = new List<ChoiceRequest>();
            private readonly List<Pending> _pending = new List<Pending>();

            /// <summary>SelectTarget 是否即时回答（false＝挂起等用例回答）。</summary>
            public bool InstantTarget;
            /// <summary>即时回答时选谁（null＝第一个候选）。</summary>
            public System.Func<ChoiceRequest, string> Pick;
            public bool CancelTarget;
            /// <summary>下一次 SelectTarget 请求直接抛异常的网关故障。</summary>
            public bool ThrowOnTarget;
            /// <summary>快照计数探针（由用例注入）：用于断言"提示前的快照已发出"。</summary>
            public System.Func<int> SnapshotCount;
            /// <summary>排序窗到达时的观测点（在回包前调用）。</summary>
            public System.Action<ChoiceRequest> OnTriggerOrder;

            public int SnapshotsAtLastTarget = -1;
            public int PendingCount => _pending.Count;

            public int CountOf(ChoiceRequest.Kind kind)
                => Requests.Count(r => r != null && r.RequestKind == kind);

            public ChoiceRequest LastOf(ChoiceRequest.Kind kind)
                => Requests.LastOrDefault(r => r != null && r.RequestKind == kind);

            public Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                Requests.Add(req);
                if (req.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
                {
                    OnTriggerOrder?.Invoke(req);
                    var r = new ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                    for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                    return Task.FromResult(r);
                }
                if (req.RequestKind == ChoiceRequest.Kind.SelectHandCards &&
                    req.HandCardsPurpose == ChoiceRequest.HandCardsPurposes.HandLimitDiscard)
                {
                    var discard = new TaskCompletionSource<ChoiceResult>();
                    _pending.Add(new Pending { Req = req, Tcs = discard });
                    return discard.Task;
                }
                if (req.RequestKind == ChoiceRequest.Kind.SelectTarget)
                {
                    SnapshotsAtLastTarget = SnapshotCount?.Invoke() ?? -1;
                    if (ThrowOnTarget)
                    {
                        ThrowOnTarget = false;
                        throw new System.InvalidOperationException("探针网关故障");
                    }
                    if (InstantTarget)
                    {
                        string uid = CancelTarget ? null : (Pick?.Invoke(req)
                            ?? (req.OptionUids != null && req.OptionUids.Count > 0 ? req.OptionUids[0] : null));
                        return Task.FromResult(new ChoiceResult
                        {
                            RequestId = req.RequestId, SelectedUid = uid, Cancelled = CancelTarget,
                        });
                    }
                    var tcs = new TaskCompletionSource<ChoiceResult>();
                    _pending.Add(new Pending { Req = req, Tcs = tcs });
                    return tcs.Task;
                }
                return Task.FromResult(new ChoiceResult { RequestId = req.RequestId, Cancelled = false });
            }

            public void AnswerUid(string uid)
            {
                Assert.IsTrue(_pending.Count > 0, "前置：应有一个待回应的规则选择窗");
                var p = _pending[0];
                _pending.RemoveAt(0);
                p.Tcs.TrySetResult(new ChoiceResult { RequestId = p.Req.RequestId, SelectedUid = uid });
            }

            public void AnswerDiscard(string uid)
            {
                var p = _pending[0];
                _pending.RemoveAt(0);
                p.Tcs.SetResult(new ChoiceResult { RequestId = p.Req.RequestId, SelectedUids = new List<string> { uid } });
            }

            public void AnswerCancel()
            {
                Assert.IsTrue(_pending.Count > 0, "前置：应有一个待回应的规则选择窗");
                var p = _pending[0];
                _pending.RemoveAt(0);
                p.Tcs.TrySetResult(new ChoiceResult { RequestId = p.Req.RequestId, Cancelled = true });
            }

            /// <summary>网关异常（模拟断线／序列化失败）。</summary>
            public void FailPending()
            {
                Assert.IsTrue(_pending.Count > 0, "前置：应有一个待回应的规则选择窗");
                var p = _pending[0];
                _pending.RemoveAt(0);
                p.Tcs.TrySetException(new System.InvalidOperationException("探针断线"));
            }

            public ChoiceRequest PendingRequest => _pending.Count > 0 ? _pending[0].Req : null;
        }

        private static int CountStacked(GameInitializer g, string effectId)
            => g.StackManager.Entries.Count(e => e.EffectDataEffect?.EffectId == effectId);

        private static int CountGraveyard(GameInitializer g, int pid)
            => g.ZoneManager.GetZoneCards(CardZone.Graveyard, pid).Count;

        // ==================== ① 领袖：提交前持续持锁，最后释放 ====================

        /// <summary>
        /// 【红例】`TestLeader_牺牲提交前持续持有原子段_最后释放`。
        /// 修前（红）：`EnforceUntilOne` 只把"请求 + 回包等待"包在 `HoldDecisionAsync` 里，回包一落地
        /// 锁就松开 —— 复检／牺牲／重复收敛全在锁外，牺牲落地瞬间对手已可出牌，且排序窗可能抢在牺牲之前。
        /// 正确行为：等待期对手出牌/让过被拒；牺牲落地后才出现排序，且排序窗到达时牺牲已经进了墓地；
        /// 全部结束（原子段归零）后才解锁。
        /// </summary>
        [Scenario("SCN-SYS01D-LEADER-HOLD-UNTIL-COMMIT")]
        public void TestLeader_牺牲提交前持续持有原子段_最后释放()
        {
            var g = NewGame();
            var tm = g.TurnManager;
            tm.FirstPlayerId = 1;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = 1;

            var sitting = OnField(g, LoadAt(JcDir, "JC010_qingshoufeinandier"), 1);      // 真实领袖先在场
            Assert.IsTrue(LeaderRule.IsLeader(sitting), "前置：JC010 是真实领袖");
            var playable = PlayableInHand(g, 2, "T_rs_l_p2");
            ProvideAsset(g, 2, CardColor.Blue);

            int snapshots = 0;
            tm.OnAsyncSettlementCompleted += () => snapshots++;
            var gw = new SacGateway { SnapshotCount = () => snapshots };
            g.SetInputGateway(gw);

            // 第二张领袖：探针带一条"死亡触发"，用于观测"牺牲之后才排序"
            var entering = OnField(g, Probe("T_rs_l_second", leader: true, timing: EffectTiming.OnCardDied), 1);

            Assert.AreEqual(1, gw.PendingCount, "超限 → 立刻下发一次领袖牺牲选择（等待回包）");
            Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectTriggerOrder),
                "牺牲还没提交，排序窗不得抢先弹出");
            Assert.IsTrue(tm.IsAtomicLocked, "等待回包期间持原子锁");
            Assert.IsTrue(tm.AtomicSectionDepth >= 1,
                $"规则层分段已取得（实际深度 {tm.AtomicSectionDepth}）——不是只靠决策持锁");
            Assert.IsTrue(gw.SnapshotsAtLastTarget >= 1,
                "提示前必须公布足以让候选可点的快照（否则客户端按旧投影开窗、点不到）");

            // 权威入口在锁内拒绝对手行动（出牌/让过）
            tm.Pass(2);
            Assert.AreEqual(1, tm.PriorityPlayerId, "持锁期间让过被拒（行动权不得转移）");
            Assert.IsFalse(tm.PlayCard(2, playable.UID), "持锁期间出牌被拒");
            Assert.AreEqual(CardZone.Hand, playable.CurrentZone, "被拒后卡仍在手牌");

            // 排序窗到达时，被牺牲的那张必须已经在墓地
            CardZone zoneAtOrder = CardZone.AreaZone;
            gw.OnTriggerOrder = _ => zoneAtOrder = entering.CurrentZone;

            gw.AnswerUid(entering.UID);

            Assert.AreEqual(CardZone.Graveyard, entering.CurrentZone, "按回包牺牲指定领袖");
            Assert.AreEqual(CardZone.AreaZone, sitting.CurrentZone, "未被选中的真实领袖保留");
            Assert.AreEqual(1, LeaderRule.LeadersOnField(g.CardManager, 1).Count, "收敛到 1 个领袖");
            Assert.AreEqual(1, gw.CountOf(ChoiceRequest.Kind.SelectTriggerOrder),
                "牺牲落地后才出现一次排序窗");
            Assert.AreEqual(CardZone.Graveyard, zoneAtOrder,
                "排序窗到达时牺牲已进墓地（不是牺牲前抢跑）");
            Assert.AreEqual(1, CountStacked(g, "T_rs_l_second_noop"),
                "被规则牺牲者自身的死亡触发照常收集、且只收一次");

            Assert.IsFalse(tm.IsAtomicLocked, "整段结束后释放原子锁（恢复正常输入）");
            Assert.AreEqual(0, tm.AtomicSectionDepth, "分段计数归零（配对释放，无泄漏）");
            Assert.IsFalse(g.CardManager.RuleSacrifices.IsSessionRunning, "会话已结束（无悬挂的收敛循环）");
        }

        // ==================== ② 道途：先选择并牺牲，随后统一排序 ====================

        /// <summary>
        /// 【红例】`TestPath_结附超限先选择并牺牲_随后统一排序`。
        /// 覆盖三种回包时序（延迟／即时／headless）：
        ///  · 新道途在选择前就可点（提示前推快照）；
        ///  · 记录"结附落点的进场触发"与"牺牲死亡触发"各收一次、无抢窗（同一批只开一个排序窗）；
        ///  · 场上没有声明该规则的道途时，两张道途共存。
        /// 修前（红）：道途完全没有原子段（`PathRule` 只有 `HoldDecisionAsync`），回包后的复检与牺牲在锁外。
        /// </summary>
        [Scenario("SCN-SYS01D-PATH-CHOOSE-THEN-ORDER")]
        public void TestPath_结附超限先选择并牺牲_随后统一排序()
        {
            foreach (string mode in new[] { "defer", "instant", "headless" })
            {
                var g = NewGame();
                var tm = g.TurnManager;
                int snapshots = 0;
                tm.OnAsyncSettlementCompleted += () => snapshots++;
                var gw = new SacGateway { InstantTarget = mode == "instant", SnapshotCount = () => snapshots };
                // 即时回包模式：选**候选里最后一张**（＝刚结附的探针），与延迟模式的回答口径一致
                gw.Pick = req => (req.OptionUids != null && req.OptionUids.Count > 0)
                    ? req.OptionUids[req.OptionUids.Count - 1] : null;
                if (mode == "headless") g.SetInputGateway(null);
                else g.SetInputGateway(gw);

                // 真实 JC034（印了"你只能操控至多一个道途"）先结附本方秘社
                var declared = AttachToCouncil(g, LoadAt(JcDir, "JC034_xinshouzhidao"), 1);
                Assert.IsTrue(PathRule.IsPath(declared), "前置：JC034 是道途");

                // 第二张道途（探针：带一条进场触发 + 一条死亡触发，用于数"各收一次"）
                var second = AttachToCouncil(g,
                    Probe("T_rs_p_second", subCategory: "道途",
                        category: CardCategory.Attachment, timing: EffectTiming.EnterTrigger), 1);

                if (mode == "defer")
                {
                    Assert.AreEqual(1, gw.PendingCount, $"道途超限 → 下发一次牺牲选择（mode={mode}）");
                    Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectTriggerOrder),
                        $"选择期间不得开排序窗（mode={mode}）");
                    Assert.IsTrue(tm.IsAtomicLocked, $"等待道途牺牲选择期间持原子锁（mode={mode}）");
                    Assert.IsTrue(gw.SnapshotsAtLastTarget >= 1,
                        $"提示前已推快照（新结附卡可点，mode={mode}）");

                    CardZone zoneAtOrder = CardZone.AttachedZone;
                    gw.OnTriggerOrder = _ => zoneAtOrder = second.CurrentZone;
                    gw.AnswerUid(second.UID);

                    Assert.AreEqual(CardZone.Graveyard, zoneAtOrder,
                        $"排序窗到达时道途牺牲已落地（mode={mode}）");
                }

                Assert.AreEqual(CardZone.Graveyard, second.CurrentZone,
                    $"超限的道途被规则牺牲（mode={mode}）");
                Assert.AreEqual(CardZone.AttachedZone, declared.CurrentZone,
                    $"先结附且声明规则的 JC034 保留（mode={mode}）");
                Assert.AreEqual(1, PathRule.PathsOnField(g.CardManager, 1).Count,
                    $"收敛到 1 张道途（mode={mode}）");
                if (mode != "headless")
                    Assert.AreEqual(1, CountStacked(g, "T_rs_p_second_noop"),
                        $"结附落点的进场触发照常收集、只收一次（mode={mode}）");
                // headless 无网关也无 View：排序阶段由 View 驱动，堆叠断言不适用（此处只验收敛与解锁）
                Assert.IsTrue(gw.CountOf(ChoiceRequest.Kind.SelectTriggerOrder) <= 1,
                    $"规则牺牲与进场触发合成同一批，最多一个排序窗（mode={mode}）");
                Assert.IsFalse(tm.IsAtomicLocked, $"结束后解锁（mode={mode}）");
                Assert.AreEqual(0, tm.AtomicSectionDepth, $"分段计数归零（mode={mode}）");
            }

            // 对照：场上没有任何卡声明该规则 ⇒ 两张道途可共存。
            // 注意：当前**全部**真实道途（JC034／WM027／XQ013）都印了"至多一个道途"，
            // 所以"无声明"这一侧只能用探针表达（与 `P3PathUniquenessTests` 同款口径）。
            var no = NewGame();
            no.SetInputGateway(null);
            var a = AttachToCouncil(no, Probe("T_rs_p_plain_a", subCategory: "道途",
                category: CardCategory.Attachment), 1);
            var b = AttachToCouncil(no, Probe("T_rs_p_plain_b", subCategory: "道途",
                category: CardCategory.Attachment), 1);
            Assert.IsTrue(PathRule.IsPath(a) && PathRule.IsPath(b), "前置：两张都是道途");
            Assert.AreEqual(2, PathRule.PathsOnField(no.CardManager, 1).Count,
                "未印该规则 ⇒ 两张道途互不限制");
        }

        // ==================== ③ 独有：夺控与翻正走同一持锁结算 ====================

        [Scenario("SCN-JC082-UNIQUE-COUNCIL-LABELS")]
        public void TestJC082_两本收藏冲突时客户端均显示附属于你的秘社()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Single();
            var template = LoadAt(JcDir, "JC082_suoyazhishu");
            game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(template, 1), 1);
            game.PlayerManager.GrantTemporaryMana(1, 4);

            CardInstance PlayBook()
            {
                BtFixture.Action(game);
                var book = BtFixture.Hand(game, template.UID);
                TestGateway.Install(game, new AutoAnswerGateway { ModeChoice = 1 });
                var play = tm.PlayModeCardAsync(1, book.UID);
                Assert.IsTrue(play.IsCompletedSuccessfully && play.Result, "从手牌选择收藏并打出");
                BtFixture.AssertStacked(game, book);
                return book;
            }

            var first = PlayBook();
            JzWmFixture.Settle(game);
            Assert.AreEqual(council, first.AttachedTo);
            var second = PlayBook();
            GameSnapshot latest = null;
            GameSnapshot offered = null;
            tm.OnAsyncSettlementCompleted += () => latest = game.BuildSnapshotFor(1);
            var gateway = new SacGateway
            {
                SnapshotCount = () =>
                {
                    offered = latest;
                    return offered == null ? 0 : 1;
                },
            };
            game.SetInputGateway(gateway);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.IsTrue(tm.IsAtomicLocked);
            var choice = gateway.PendingRequest;
            Assert.IsTrue(choice?.Prompt?.StartsWith("独有") == true);
            Assert.AreEqual(2, choice.OptionUids.Count);
            Assert.IsTrue(choice.OptionUids.Contains(first.UID) && choice.OptionUids.Contains(second.UID));
            Assert.IsNotNull(offered, "下发独有选择前应公布候选快照");

            using var client = new ClientMatchView(new NetClientCardManager(), 1, ownsCardManager: true);
            client.ApplySnapshot(SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(offered)));
            var cards = choice.OptionUids.Select(uid => client.ClientCardManager.GetInstance(uid)).ToList();
            Assert.AreEqual(PickPresentation.CardGridWindow, CardPickChannel.Decide(cards, choice.PlayerId, multiSelect: false));
            foreach (var card in cards)
            {
                Assert.IsNotNull(card);
                Assert.AreEqual(council.UID, card.AttachedTo?.UID, "选择请求送达时应已绑定秘社");
                Assert.AreEqual("附属于你的秘社", CardZoneLabel.Describe(card, choice.PlayerId, null,
                    client.ClientAreaManager.GetSlotIndex));
            }
            gateway.AnswerUid(second.UID);
            Assert.AreEqual(CardZone.Graveyard, second.CurrentZone);
            Assert.AreEqual(council, first.AttachedTo);
            Assert.IsFalse(tm.IsAtomicLocked);
        }

        /// <summary>
        /// 【红例】`TestUnique_夺控与翻正冲突走同一持锁结算`。
        /// 同一角色同时可能由三条落点（原地夺控／移动换边／翻正）进入收敛：
        ///  · 每种落点都只询问一次（移动换边不得被 `TransferOwnership` 与落点钩子各问一次）；
        ///  · 等待回包期间持锁，选完只剩一张；
        ///  · 不同身份／不同控制者／暗藏者不构成冲突（口径对照）。
        /// 修前（红）：`UniqueRule` 的回包后复检与牺牲在锁外，且与领袖共用角色时可并发开两窗。
        /// </summary>
        [Scenario("SCN-SYS01D-UNIQUE-CONTROL-CONFLICT")]
        public void TestUnique_夺控与翻正冲突走同一持锁结算()
        {
            var template = LoadAt(LcDir, "LC030_Jluobocihaidiao");
            Assert.IsFalse(string.IsNullOrWhiteSpace(template.UniqueField), "前置：LC030 是独有卡");

            // ① 原地夺控（`ZoneManager.ChangeController`）
            {
                var g = NewGame();
                var mine = OnField(g, template, 1);
                var theirs = OnField(g, template, 2);
                Assert.AreEqual(CardZone.AreaZone, theirs.CurrentZone, "前置：对手的同身份独有在场");
                var gw = new SacGateway();
                g.SetInputGateway(gw);

                g.ZoneManager.ChangeController(theirs, 1);

                Assert.AreEqual(1, gw.PendingCount, "夺控造成同身份复数 → 下发一次牺牲选择");
                Assert.AreEqual(2, gw.PendingRequest?.OptionUids?.Count ?? -1, "候选＝两张同身份独有");
                Assert.IsTrue(g.TurnManager.IsAtomicLocked, "等待选择期间持原子锁");

                gw.AnswerUid(mine.UID);

                Assert.AreEqual(CardZone.Graveyard, mine.CurrentZone, "按回包牺牲原有那张");
                Assert.AreEqual(CardZone.AreaZone, theirs.CurrentZone, "被夺控的那张保留");
                Assert.AreEqual(1, UniqueRule.SameIdentityOnField(g.CardManager, 1, template.UniqueField).Count,
                    "收敛到 1 张");
                Assert.IsFalse(g.TurnManager.IsAtomicLocked, "结束后解锁");
            }

            // ② 移动换边（`MoveToArea` 内部 `TransferOwnership`）—— 只问一次
            {
                var g = NewGame();
                var mine = OnField(g, template, 1, 0);
                var theirs = OnField(g, template, 2, 1);
                var gw = new SacGateway();
                g.SetInputGateway(gw);

                g.ZoneManager.MoveToArea(theirs, Area(g, 0), 1);

                Assert.AreEqual(1, gw.CountOf(ChoiceRequest.Kind.SelectTarget),
                    "移动换边只询问一次（`TransferOwnership` 与落点钩子不得各问一次）");
                gw.AnswerUid(theirs.UID);
                Assert.AreEqual(1, UniqueRule.SameIdentityOnField(g.CardManager, 1, template.UniqueField).Count,
                    "换边后仍收敛到 1 张");
                Assert.AreEqual(CardZone.AreaZone, mine.CurrentZone, "未被选中的保留");
            }

            // ③ 翻正（暗藏不占名额；翻正后才计入）
            {
                var g = NewGame();
                var faceUp = OnField(g, template, 1);
                var covert = OnFieldCovert(g, template, 1);
                Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "前置：同身份暗藏者可以共存");
                Assert.AreEqual(1, UniqueRule.SameIdentityOnField(g.CardManager, 1, template.UniqueField).Count,
                    "暗藏者不占独有名额");
                var gw = new SacGateway();
                g.SetInputGateway(gw);

                g.CardManager.RevealCard(covert);

                Assert.AreEqual(1, gw.PendingCount, "翻正后计入 ⇒ 超限，下发一次牺牲选择");
                Assert.IsTrue(g.TurnManager.IsAtomicLocked, "等待选择期间持原子锁");
                gw.AnswerUid(covert.UID);
                Assert.AreEqual(1, UniqueRule.SameIdentityOnField(g.CardManager, 1, template.UniqueField).Count,
                    "翻正冲突同样收敛到 1 张");
                Assert.AreEqual(CardZone.AreaZone, faceUp.CurrentZone, "先在场的那张保留");
            }

            // ④ 对照：不同身份不冲突；对手各一张不冲突
            {
                var g = NewGame();
                var gw = new SacGateway { InstantTarget = true };
                g.SetInputGateway(gw);
                OnField(g, Probe("T_rs_u_a", unique: "T_RS_UA"), 1);
                OnField(g, Probe("T_rs_u_b", unique: "T_RS_UB"), 1);
                OnField(g, Probe("T_rs_u_c", unique: "T_RS_UA"), 2);
                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectTarget),
                    "不同独有身份、以及分属不同控制者 ⇒ 不构成冲突（不询问）");
            }
        }

        // 8912015：回合临时夺控到期，第二张亚洛尔仍在原控制者场上。
        public void TestEndRecover_归还独有牺牲后自动检查手牌并推进()
        {
            foreach (bool over in new[] { false, true })
            {
                var g = NewGame();
                var tm = g.TurnManager;
                var angel = LoadAt(JcDir, "JC081_yaluoer");
                var borrowed = OnField(g, angel, 2);
                var spell = LoadAt(JcDir, "JC129_caokongxinzhi");
                g.EffectEngine.ResolveEffect(spell.EffectDataList.First(e => e.EffectId == "JC129_1_GainControlUntilEndOfTurn"),
                    g.CardManager.CreateCardInstance(spell, 1), borrowed);
                Assert.AreEqual(1, borrowed.ControllerId);
                var other = OnField(g, angel, 2);
                CardInstance discard = null;
                if (over)
                    for (int i = tm.GetHandOf(2).Count; i <= tm.GetHandLimit(2); i++)
                        discard = PlayableInHand(g, 2, $"recover_{i}");
                var gw = new SacGateway();
                g.SetInputGateway(gw);
                int turn = tm.TurnCount;
                Assert.IsTrue(tm.JumpToPhase(TurnManager.TurnPhase.EndRecover, 0, out var error), error);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gw.PendingRequest?.RequestKind);
                Assert.IsTrue(tm.IsAtomicLocked);
                gw.AnswerUid(other.UID);
                Assert.AreEqual(CardZone.Graveyard, other.CurrentZone);
                Assert.AreEqual(2, borrowed.ControllerId);
                if (over)
                {
                    Assert.AreEqual(TurnManager.TurnPhase.EndRecover, tm.CurrentPhase);
                    Assert.AreEqual(ChoiceRequest.HandCardsPurposes.HandLimitDiscard, gw.PendingRequest?.HandCardsPurpose);
                    Assert.AreEqual(1, gw.PendingRequest.NumberMin);
                    gw.AnswerDiscard(discard.UID);
                    Assert.AreEqual(CardZone.Graveyard, discard.CurrentZone);
                }
                Assert.AreEqual(turn + 1, tm.TurnCount, "空栈恢复步骤无需双方再让过");
                Assert.AreEqual(0, gw.PendingCount);
            }
        }

        // ==================== ④ 同一操作里领袖与独有串行收敛 ====================

        /// <summary>
        /// 【红例】`TestRuleSacrifice_领袖与独有同时冲突_串行重算`。
        /// 同一次落点触发两类冲突：先处理领袖，再用**新场况**重算独有 ——
        /// 若独有冲突仍在（本次牺牲的是另一张卡），才用新候选开第二个窗；
        /// 同一时刻只挂一个有效请求；两次牺牲的死亡触发合进**一个**排序窗（同一原子操作）。
        /// 修前（红）：三条规则各起一条异步链，`LeaderRule` 与 `UniqueRule` 会并发下发两个选择窗。
        /// </summary>
        [Scenario("SCN-SYS01D-LEADER-UNIQUE-SERIAL")]
        public void TestRuleSacrifice_领袖与独有同时冲突_串行重算()
        {
            var g = NewGame();
            var tm = g.TurnManager;
            int snapshots = 0;
            tm.OnAsyncSettlementCompleted += () => snapshots++;
            var gw = new SacGateway { SnapshotCount = () => snapshots };

            // A：领袖 + 独有「Y」（先在场）
            var a = OnField(g, Probe("T_rs_lu_a", unique: "T_RS_Y", leader: true, timing: EffectTiming.OnCardDied), 1);
            // B：非领袖 + 独有「X」
            var b = OnField(g, Probe("T_rs_lu_b", unique: "T_RS_X", timing: EffectTiming.OnCardDied), 1);
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "前置：A 在场");
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone, "前置：B 在场（身份不同，不冲突）");

            g.SetInputGateway(gw);

            // C：领袖 + 独有「X」 ⇒ 领袖冲突{A,C} 与 独有冲突{B,C} 同时成立
            var c = OnField(g, Probe("T_rs_lu_c", unique: "T_RS_X", leader: true, timing: EffectTiming.OnCardDied), 1);

            Assert.AreEqual(1, gw.PendingCount, "同一时刻只开放一个有效请求");
            var firstWindow = gw.PendingRequest;
            Assert.IsTrue(firstWindow?.Prompt?.StartsWith("领袖") == true,
                $"首个窗口应是领袖裁决（实际：{firstWindow?.Prompt}）");
            Assert.AreEqual(2, firstWindow.OptionUids.Count, "领袖候选＝A 与 C");

            // 牺牲 A（不是刚进场的 C）⇒ 领袖冲突解决，但独有「X」仍是 B 与 C 两张 ⇒ 必须再问一次
            gw.AnswerUid(a.UID);
            Assert.AreEqual(CardZone.Graveyard, a.CurrentZone, "第一次牺牲落地（A）");

            Assert.AreEqual(1, gw.PendingCount, "领袖裁决后仍有独有冲突 ⇒ 再开一个窗（串行，不是并发）");
            var secondWindow = gw.PendingRequest;
            Assert.IsTrue(secondWindow?.Prompt?.StartsWith("独有") == true,
                $"第二个窗口应是独有裁决（实际：{secondWindow?.Prompt}）");
            CollectionAssertContainsAll(secondWindow.OptionUids, new[] { b.UID, c.UID },
                "独有候选已按新场况重算（B 与 C，不含已牺牲的 A）");

            gw.AnswerUid(b.UID);
            Assert.AreEqual(CardZone.Graveyard, b.CurrentZone, "第二次牺牲落地（B）");

            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone, "最后保留刚进场的 C");
            Assert.AreEqual(1, LeaderRule.LeadersOnField(g.CardManager, 1).Count, "领袖收敛到 1");
            Assert.AreEqual(1, UniqueRule.SameIdentityOnField(g.CardManager, 1, "T_RS_X").Count,
                "独有「X」收敛到 1");
            Assert.AreEqual(2, gw.CountOf(ChoiceRequest.Kind.SelectTarget), "整段一共只问两次");
            Assert.AreEqual(1, gw.CountOf(ChoiceRequest.Kind.SelectTriggerOrder),
                "两次牺牲的死亡触发合进同一个排序窗（同一原子操作，不分多次）");
            Assert.AreEqual(2, gw.LastOf(ChoiceRequest.Kind.SelectTriggerOrder)?.OptionUids?.Count ?? -1,
                "排序窗里两条触发（A 与 B 的死亡）");
            Assert.IsFalse(tm.IsAtomicLocked, "全部收敛后解锁");
            Assert.AreEqual(0, tm.AtomicSectionDepth, "分段计数归零");
        }

        private static void CollectionAssertContainsAll(List<string> actual, string[] expected, string message)
        {
            Assert.IsNotNull(actual, message);
            foreach (var uid in expected)
                Assert.IsTrue(actual.Contains(uid), $"{message}（缺 {uid}，实际 {string.Join("、", actual)}）");
        }

        // ==================== ⑤ 失败与旧回包只释放当前操作 ====================

        /// <summary>
        /// 【红例】`TestRuleSacrifice_失败与旧回包仅释放当前操作`。
        /// 覆盖：回包失效（非法 UID）／取消／网关异常／换局后迟到回包；
        /// 以及三种持锁状态（无外层、外层已有持有、没有任何触发可排序）下的最终锁与可操作性。
        /// 修前（红）：异常与兜底路径散在锁外，取消后是否解锁取决于具体分支；换局后旧回包会落到新局。
        /// </summary>
        [Scenario("SCN-SYS01D-ABORT-ONLY-CURRENT")]
        public void TestRuleSacrifice_失败与旧回包仅释放当前操作()
        {
            // ① 非法 UID → 既有确定性兜底（牺牲最新进场的那张），锁照常释放
            {
                var g = NewGame();
                var gw = new SacGateway();
                g.SetInputGateway(gw);
                var first = OnField(g, Probe("T_rs_f_a", leader: true), 1);
                var second = OnField(g, Probe("T_rs_f_b", leader: true), 1);
                gw.AnswerUid("no_such_uid");
                Assert.AreEqual(CardZone.Graveyard, second.CurrentZone, "非法回包 → 兜底牺牲最新进场者");
                Assert.AreEqual(CardZone.AreaZone, first.CurrentZone, "非法回包不得误伤先在场者");
                Assert.IsFalse(g.TurnManager.IsAtomicLocked, "兜底路径同样释放原子锁");
                Assert.AreEqual(0, g.TurnManager.AtomicSectionDepth, "分段计数归零");
            }

            // ② 取消回包 → 同样兜底，锁照常释放
            {
                var g = NewGame();
                var gw = new SacGateway();
                g.SetInputGateway(gw);
                OnField(g, Probe("T_rs_f_c", leader: true), 1);
                var second = OnField(g, Probe("T_rs_f_d", leader: true), 1);
                gw.AnswerCancel();
                Assert.AreEqual(CardZone.Graveyard, second.CurrentZone, "取消 → 兜底牺牲最新进场者");
                Assert.IsFalse(g.TurnManager.IsAtomicLocked, "取消路径不得把锁挂着");
            }

            // ③ 网关异常 → 兜底落地且解锁（异常不得把分段永久挂着）
            {
                var g = NewGame();
                var gw = new SacGateway();
                g.SetInputGateway(gw);
                OnField(g, Probe("T_rs_f_e", leader: true), 1);
                var second = OnField(g, Probe("T_rs_f_f", leader: true), 1);
                gw.FailPending();
                Assert.IsTrue(WaitUntil(() => second.CurrentZone == CardZone.Graveyard),
                    "网关异常 → 按确定性兜底落地（牺牲最新进场者）");
                Assert.IsTrue(WaitUntil(() => !g.TurnManager.IsAtomicLocked), "异常路径也必须释放原子锁");
                Assert.AreEqual(0, g.TurnManager.AtomicSectionDepth, "异常路径分段计数归零");
            }

            // ④ 换局后迟到回包：不落地到新局、也不误解锁
            {
                var g = NewGame();
                var gw = new SacGateway();
                g.SetInputGateway(gw);
                OnField(g, Probe("T_rs_f_g", leader: true), 1);
                var second = OnField(g, Probe("T_rs_f_h", leader: true), 1);
                Assert.AreEqual(1, gw.PendingCount, "前置：等待领袖选择");

                g.TurnManager.Reset();      // 换局：分段计数与闸门全部归零，会话作废
                Assert.IsFalse(g.TurnManager.IsAtomicLocked, "换局后锁归零");

                gw.AnswerUid(second.UID);
                Assert.AreEqual(CardZone.AreaZone, second.CurrentZone,
                    "换局后的迟到回包不得落地（卡不被牺牲）");
                Assert.AreEqual(0, g.TurnManager.AtomicSectionDepth,
                    "迟到回包不得再动新局的分段计数（仍为 0）");
                Assert.IsFalse(g.CardManager.RuleSacrifices.IsSessionRunning, "会话已作废");
            }

            // ⑤ 外层已有持有：规则收敛完成后继续持有外层那一段（不得掀掉外层的锁）
            {
                var g = NewGame();
                var tm = g.TurnManager;
                var gw = new SacGateway();
                g.SetInputGateway(gw);
                OnField(g, Probe("T_rs_f_i", leader: true), 1);

                tm.BeginAtomicSection();    // 模拟"外层操作仍在执行"（如出牌付费段）
                var second = OnField(g, Probe("T_rs_f_j", leader: true), 1);
                gw.AnswerUid(second.UID);
                Assert.AreEqual(CardZone.Graveyard, second.CurrentZone, "牺牲照常落地");
                Assert.IsTrue(tm.IsAtomicLocked, "外层仍持有 ⇒ 规则会话收尾不得解锁");
                Assert.AreEqual(1, tm.AtomicSectionDepth, "只剩外层那一段（规则段已配对释放）");

                tm.ReleaseAtomicAndFlushTriggers();
                Assert.IsFalse(tm.IsAtomicLocked, "外层释放后才真正解锁");
            }

            // ⑥ 没有任何触发可排序：仍要发布可恢复正常输入的最终投影
            {
                var g = NewGame();
                var tm = g.TurnManager;
                int snapshots = 0;
                tm.OnAsyncSettlementCompleted += () => snapshots++;
                var gw = new SacGateway { SnapshotCount = () => snapshots };
                g.SetInputGateway(gw);
                OnField(g, Probe("T_rs_f_k", leader: true), 1);
                var second = OnField(g, Probe("T_rs_f_l", leader: true), 1);   // 无任何触发效果
                int before = snapshots;
                gw.AnswerUid(second.UID);
                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectTriggerOrder),
                    "没有触发需要排序 ⇒ 不开排序窗");
                Assert.IsTrue(snapshots > before,
                    "即便没有排序窗，也要推最终投影（否则客户端停在旧版面上无法继续操作）");
                Assert.IsFalse(tm.IsAtomicLocked, "最终状态：解锁");
            }
        }

        public void Test规则牺牲_旧对局未回包不阻断另一局()
        {
            var first = NewGame();
            var firstGateway = new SacGateway();
            first.SetInputGateway(firstGateway);
            OnField(first, Probe("rs_local_first_a", leader: true), 1);
            var firstNewest = OnField(first, Probe("rs_local_first_b", leader: true), 1);
            Assert.AreEqual(1, firstGateway.PendingCount, "旧对局的裁决刻意挂起");

            var second = NewGame();
            var secondGateway = new SacGateway();
            second.SetInputGateway(secondGateway);
            OnField(second, Probe("rs_local_second_a", leader: true), 1);
            var secondNewest = OnField(second, Probe("rs_local_second_b", leader: true), 1);
            Assert.AreEqual(1, secondGateway.PendingCount, "不同对局应各有一条有效裁决");
            Assert.IsTrue(first.TurnManager.IsAtomicLocked && second.TurnManager.IsAtomicLocked);

            first.TurnManager.Reset();
            firstGateway.AnswerUid(firstNewest.UID);
            Assert.AreEqual(CardZone.AreaZone, firstNewest.CurrentZone, "已重置对局的迟到回包无效");
            Assert.IsTrue(second.TurnManager.IsAtomicLocked, "旧局迟到回包不能清掉本局会话或锁");
            secondGateway.AnswerUid(secondNewest.UID);
            Assert.AreEqual(CardZone.Graveyard, secondNewest.CurrentZone);
            Assert.IsFalse(second.TurnManager.IsAtomicLocked);
        }

        private static bool WaitUntil(System.Func<bool> cond, int timeoutMs = 3000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (cond()) return true;
                System.Threading.Thread.Sleep(5);
            }
            return cond();
        }
    }
}
