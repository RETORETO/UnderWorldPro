using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-09·原子操作期间的玩家选择】回归：用户口径——
    /// 「一个原子操作期间如果需要玩家选择，**玩家选择完成之前会阻塞进程**；完成前**只有持续效果**可以
    ///   影响游戏，**无法加入新的行动效果/触发效果进入堆叠**。而卡的打出（包括支付费用、额外费用、
    ///   确认忠诚等待）属于原子操作，卡的结算/效果的结算也属于原子操作。」
    ///
    /// 本套件锁定 6 组：
    ///  ① **锁原语**：计数式决策持锁（可嵌套；某个模态窗关闭**不得**把外层持锁掀掉；`Reset()` 归零）；
    ///     持锁期间 `Pass` / `PlayCard` / `ActivateAbility` 一律被拒。
    ///  ② **引擎挂起即持锁**：弃牌 / 封印取手牌 / 检索 / 可选支付 / 多玩家逐位牺牲——窗口未点击前
    ///     `IsAtomicLocked == true`，且**后续动作不得抢先执行**（挂起-续算）；选择交付后释放并续算一次。
    ///  ③ **联机决策等待持锁**：领袖 / 道途 / 遏制 / 预测 / JC119 免费打出取目标（服务端无 View）。
    ///  ④ **打出卡原子段**：从确认忠诚起持锁（`OnCardPlayed` 时刻可观测），结束后释放；早退不泄漏。
    ///  ⑤ **激活（宣布使用效果）原子段**：入堆叠时刻可观测持锁；早退不泄漏。
    ///  ⑥ **恢复步骤手牌上限弃牌**：等待玩家选择期间持锁，完成/异常后释放。
    /// </summary>
    public class P3AtomicDecisionLockTests : TestRunner
    {
        // ==================== 装配 / 探针 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20260920 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = category == CardCategory.Character ? 4 : -1,
            };
            tmpl._effectsInjected = true;   // 否则 CardEffectFactory.EnsureEffects 会清空注入的效果
            return tmpl;
        }

        /// <summary>【领袖】探针：模板固有授予【领袖】（走 `HasInherentKeyword`，不依赖持续效果注册时机）。</summary>
        private static PlayerCardData LeaderProbe(string uid) => KeywordProbe(uid, "领袖");

        /// <summary>【道途】探针：附属 + 子类别＝道途（`PathRule.IsPath` 读子类别）。</summary>
        private static PlayerCardData PathProbe(string uid)
        {
            var tmpl = Probe(uid, CardCategory.Attachment);
            tmpl.SubCategories.Add("道途");
            return tmpl;
        }

        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>把一张「道途」结附到本方秘社上（与 `EffectEngine.AttachSearchedCard` 的秘社落点同款）。</summary>
        private static CardInstance AttachToCouncil(GameInitializer game, PlayerCardData tmpl, int playerId)
        {
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, playerId);
            Assert.IsTrue(council != null && council.Count > 0, "前置：该玩家有秘社实例");
            var host = council[0];
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            card.IsAttached = true;
            card.AttachedTo = host;
            host.AttachedCards.Add(card);
            game.ZoneManager.MoveToAttachedZone(card, "", playerId);
            return card;
        }

        private static PlayerCardData KeywordProbe(string uid, string keyword)
        {
            var tmpl = Probe(uid);
            var cont = new EffectData
            {
                EffectId = uid + "_cont",
                Timing = EffectTiming.Continuous,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = keyword, Amount = 1 },
                },
            };
            tmpl.EffectDataList.Add(cont);
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            return card;
        }

        private static CardInstance ToHand(GameInitializer game, PlayerCardData tmpl, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToHand(card, playerId);
            return card;
        }

        private static EffectData ActionEffect(string id, params (ActionVerb Verb, string[] Args)[] actions)
        {
            var e = new EffectData
            {
                EffectId = id,
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>(),
            };
            foreach (var (verb, args) in actions)
            {
                var a = new EffectAction { Verb = verb, Args = new Array<string>() };
                if (args != null) foreach (var s in args) a.Args.Add(s ?? "");
                e.Actions.Add(a);
            }
            return e;
        }

        /// <summary>0 费响应型事务卡（C 档：只要手牌/忠诚/费用满足即可打出入堆叠，不受行动步骤门禁）。</summary>
        private static CardInstance MakePlayableCard(GameInitializer game, int playerId, string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针事务_" + uid, Cost = 0, Defense = -1,
                CategoryFlag = CardCategory.Sorcery,
            };
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_e",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Cost = 0,
                Duration = "瞬时",
            });
            tmpl._effectsInjected = true;
            var inst = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToHand(inst, playerId);
            return inst;
        }

        private static void ProvideMana(GameInitializer game, int playerId)
        {
            var tmpl = Probe($"TS_lock_mana_{playerId}", CardCategory.Attachment);
            tmpl.Colors.Add(CardColor.Blue);
            var asset = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToAsset(asset, playerId);
        }

        private static string FirstArea(GameInitializer game) => game.AreaManager.GetOrderedAreaUids()[0];

        // ==================== 桩：待回应的"窗口"队列（真实窗口语义：点了才回包） ====================

        /// <summary>
        /// 【5-B·2026-10-27】原 `（已删除的）IGameUIHooks` 异步窗桩改接**网关**：`RequestChoice` 返回未完成的 `Task`
        /// 即"窗口开着等玩家"，`ClickXxx/AnswerNumber` 就是"玩家点了"。
        /// 公开的 `XxxPending` 队列名保持不变 ⇒ 用例体的原子锁断言（"等待期间锁仍持有"）零改动。
        /// 只按 `Kind` 分流（选择卡类再按 Prompt 区分"封印"与"弃牌"），不改任何规则。
        /// </summary>
        private sealed class AsyncHooks : Script.Net.IInputGateway
        {
            public sealed class PendingWindow
            {
                public int PlayerId;
                public List<string> Candidates = new List<string>();
                public string RequestId;
                public int MultiCount;
                /// <summary>原始请求（只读取证用：断言用途标记等"形状判断不了"的语义字段）。</summary>
                public Script.Net.ChoiceRequest Req;
                public System.Threading.Tasks.TaskCompletionSource<Script.Net.ChoiceResult> Tcs;
            }

            public readonly List<PendingWindow> PickPending = new List<PendingWindow>();
            public readonly List<PendingWindow> DiscardPending = new List<PendingWindow>();
            /// <summary>恢复步骤"手牌上限弃牌"＝一窗选够 N 张 ⇒ 单独一队（与 `DiscardPending` 同语义）。</summary>
            public readonly List<PendingWindow> DiscardLimitPending = new List<PendingWindow>();
            public readonly List<PendingWindow> NumberPending = new List<PendingWindow>();
            public readonly List<PendingWindow> PlayTargetPending = new List<PendingWindow>();
            /// <summary>玩家目标：本套件不涉及"等它"，直接回第一个候选（避免挂死）。</summary>
            public int PlayerTargetAnswered;

            /// <summary>数值输入"确认值"（-1＝取消）；被问到时立即回包（用于非挂起语义的用例）。</summary>
            public bool AutoAnswerNumber = false;
            public int AutoNumber = -1;

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
                Script.Net.ChoiceRequest req)
            {
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                switch (req?.RequestKind)
                {
                    case Script.Net.ChoiceRequest.Kind.SelectHandCard:
                    {
                        var w = Enqueue(req, playerId);
                        // 封印取手牌 vs 弃牌：同一个 Kind，只能按 Prompt 区分（测试桩限定，生产不依赖）
                        if ((req.Prompt ?? "").Contains("封印")) PickPending.Add(w);
                        else DiscardPending.Add(w);
                        return w.Tcs.Task;
                    }
                    case Script.Net.ChoiceRequest.Kind.SelectDeckCard:
                    {
                        var w = Enqueue(req, playerId);
                        PickPending.Add(w);
                        return w.Tcs.Task;
                    }
                    case Script.Net.ChoiceRequest.Kind.SelectZoneCard:
                    {
                        var w = Enqueue(req, playerId);
                        PickPending.Add(w);
                        return w.Tcs.Task;
                    }
                    case Script.Net.ChoiceRequest.Kind.SelectTarget:
                    {
                        var w = Enqueue(req, playerId);
                        PlayTargetPending.Add(w);
                        return w.Tcs.Task;
                    }
                    case Script.Net.ChoiceRequest.Kind.SelectHandCards:
                    {
                        var w = Enqueue(req, playerId);
                        w.MultiCount = req.NumberMax > 0 ? req.NumberMax : (req.OptionUids?.Count ?? 0);
                        DiscardLimitPending.Add(w);
                        return w.Tcs.Task;
                    }
                    case Script.Net.ChoiceRequest.Kind.NumberInput:
                        if (AutoAnswerNumber) { r.SelectedAmounts.Add(AutoNumber); return System.Threading.Tasks.Task.FromResult(r); }
                        {
                            var w = Enqueue(req, playerId);
                            NumberPending.Add(w);
                            return w.Tcs.Task;
                        }
                    case Script.Net.ChoiceRequest.Kind.SelectPlayer:
                        PlayerTargetAnswered++;
                        r.SelectedPlayerId = (req.OptionPlayerIds != null && req.OptionPlayerIds.Count > 0)
                            ? req.OptionPlayerIds[0] : -1;
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectEffectMode:
                        r.SelectedIndices.Add(0);
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectTriggerOrder:
                        for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                        break;
                    case Script.Net.ChoiceRequest.Kind.ConfirmTargets:
                    case Script.Net.ChoiceRequest.Kind.InspectCards:
                        r.Confirmed = true;
                        break;
                    case Script.Net.ChoiceRequest.Kind.CurbMarks:
                        r.Cancelled = true;      // ＝原桩"不做分配"，服务端确定性补齐
                        break;
                    case Script.Net.ChoiceRequest.Kind.PayOrTap:
                        r.Pay = true;
                        break;
                    default:
                        if (req?.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }

            private static PendingWindow Enqueue(Script.Net.ChoiceRequest req, int playerId)
                => new PendingWindow
                {
                    PlayerId = playerId,
                    Candidates = new List<string>(req?.OptionUids ?? new List<string>()),
                    RequestId = req?.RequestId,
                    Req = req,
                    Tcs = new System.Threading.Tasks.TaskCompletionSource<Script.Net.ChoiceResult>(),
                };

            private static string Resolve(List<string> candidates, string uid)
            {
                if (!string.IsNullOrEmpty(uid) && candidates != null && candidates.Contains(uid)) return uid;
                return (candidates != null && candidates.Count > 0) ? candidates[0] : null;
            }

            /// <summary>"玩家点击"最早打开的选卡窗（null＝第一候选）。</summary>
            public void ClickPick(string uid)
            {
                Assert.IsTrue(PickPending.Count > 0, "前置：应有一个等待玩家的选卡窗");
                var w = PickPending[0];
                PickPending.RemoveAt(0);
                w.Tcs.TrySetResult(new Script.Net.ChoiceResult
                {
                    RequestId = w.RequestId,
                    SelectedUid = Resolve(w.Candidates, uid),
                });
            }

            /// <summary>"玩家点击"最早打开的弃牌窗（null＝第一候选）；手牌上限弃牌优先消费多选队列。</summary>
            public void ClickDiscard(string uid)
            {
                if (DiscardLimitPending.Count > 0)
                {
                    var w = DiscardLimitPending[0];
                    DiscardLimitPending.RemoveAt(0);
                    var picked = new List<string>();
                    var first = Resolve(w.Candidates, uid);
                    if (!string.IsNullOrEmpty(first)) picked.Add(first);
                    foreach (var c in w.Candidates)
                    {
                        if (picked.Count >= w.MultiCount) break;
                        if (!string.IsNullOrEmpty(c) && !picked.Contains(c)) picked.Add(c);
                    }
                    var res = new Script.Net.ChoiceResult { RequestId = w.RequestId, Confirmed = true };
                    res.SelectedUids.AddRange(picked);
                    w.Tcs.TrySetResult(res);
                    return;
                }
                Assert.IsTrue(DiscardPending.Count > 0, "前置：应有一个等待玩家的弃牌窗");
                var d = DiscardPending[0];
                DiscardPending.RemoveAt(0);
                d.Tcs.TrySetResult(new Script.Net.ChoiceResult
                {
                    RequestId = d.RequestId,
                    SelectedUid = Resolve(d.Candidates, uid),
                });
            }

            public void AnswerNumber(int value)
            {
                Assert.IsTrue(NumberPending.Count > 0, "前置：应有一个等待玩家的数值窗");
                var w = NumberPending[0];
                NumberPending.RemoveAt(0);
                var res = new Script.Net.ChoiceResult { RequestId = w.RequestId };
                res.SelectedAmounts.Add(value);
                w.Tcs.TrySetResult(res);
            }

            /// <summary>"玩家点击"最早打开的场上高亮选择窗（null＝第一候选）。</summary>
            public void ClickPlayTarget(string uid)
            {
                Assert.IsTrue(PlayTargetPending.Count > 0, "前置：应有一个等待玩家的场上选择窗");
                var w = PlayTargetPending[0];
                PlayTargetPending.RemoveAt(0);
                w.Tcs.TrySetResult(new Script.Net.ChoiceResult
                {
                    RequestId = w.RequestId,
                    SelectedUid = Resolve(w.Candidates, uid),
                });
            }
        }

        /// <summary>联机网关桩：请求**挂起**（返回未完成 Task），由 `Answer*` 手动回包。</summary>
        private sealed class DeferGateway : Script.Net.IInputGateway
        {
            public readonly List<ChoiceRequest> Requests = new List<ChoiceRequest>();
            private readonly List<System.Threading.Tasks.TaskCompletionSource<ChoiceResult>> _pending
                = new List<System.Threading.Tasks.TaskCompletionSource<ChoiceResult>>();

            public int PendingCount => _pending.Count;

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                Requests.Add(req);
                var tcs = new System.Threading.Tasks.TaskCompletionSource<ChoiceResult>();
                _pending.Add(tcs);
                return tcs.Task;
            }

            public void AnswerUid(int index, string uid)
            {
                var r = new ChoiceResult { RequestId = Requests[index].RequestId, SelectedUid = uid };
                _pending[index].TrySetResult(r);
            }

            public void AnswerUids(int index, params string[] uids)
            {
                var r = new ChoiceResult { RequestId = Requests[index].RequestId };
                if (uids != null) foreach (var u in uids) r.SelectedUids.Add(u);
                _pending[index].TrySetResult(r);
            }

            /// <summary>
            /// 遏制（`Kind.CurbMarks`）的**合法**回包：`SelectedUids` 与 `SelectedAmounts` **成对**填。
            /// 只填 uid 不填数量在服务端会被读成"每个地区 0 个"⇒ 落进"主动确认不足量 ⇒ 拒绝落地"分支，
            /// 验的就不是"按回包落地"这条路了（`CurbRule` 的 amount 取自 `SelectedAmounts[i]`）。
            /// </summary>
            public void AnswerCurb(int index, params (string uid, int amount)[] allocations)
            {
                var r = new ChoiceResult { RequestId = Requests[index].RequestId };
                if (allocations != null)
                {
                    foreach (var (uid, amount) in allocations)
                    {
                        r.SelectedUids.Add(uid);
                        r.SelectedAmounts.Add(amount);
                    }
                }
                _pending[index].TrySetResult(r);
            }
        }

        // ==================== ① 锁原语 ====================

        public void TestAtomicLock_计数持锁_嵌套与模态不误放()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            Assert.IsFalse(tm.IsAtomicLocked, "前置：非原子段");

            tm.BeginDecisionHold();
            tm.BeginDecisionHold();
            Assert.IsTrue(tm.IsAtomicLocked, "进入决策持锁后应锁定");
            Assert.AreEqual(2, tm.DecisionHoldDepth, "计数＝2（可嵌套）");

            tm.NotifyModalOpened();
            tm.NotifyModalClosed();
            Assert.IsTrue(tm.IsAtomicLocked,
                "某个模态窗关闭**不得**把外层的决策持锁一并掀掉（旧实现会直接解锁）");

            tm.EndDecisionHold();
            Assert.IsTrue(tm.IsAtomicLocked, "计数未归零 → 仍锁定");
            tm.EndDecisionHold();
            Assert.IsFalse(tm.IsAtomicLocked, "计数归零且无模态窗 → 解锁");
        }

        public void TestAtomicLock_Reset归零不泄漏()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            tm.BeginDecisionHold();
            Assert.IsTrue(tm.IsAtomicLocked, "前置：已锁定");
            tm.Reset();
            Assert.IsFalse(tm.IsAtomicLocked, "换局/复位必须把决策持锁归零（杜绝跨局锁死）");
            Assert.AreEqual(0, tm.DecisionHoldDepth, "持锁计数归零");
        }

        public void TestAtomicLock_持锁期间拒绝让过与出牌()
        {
            var game = NewGame();
            ProvideMana(game, 1);
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = 1;
            var card = MakePlayableCard(game, 1, "TS_lock3_card");

            tm.EnterAtomic();
            tm.Pass(1);
            Assert.AreEqual(1, tm.PriorityPlayerId, "持锁期间让过被拒（行动权不得转移）");
            Assert.IsFalse(tm.PlayCard(1, card.UID), "持锁期间出牌被拒");
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "被拒后卡仍在手牌");

            tm.ExitAtomicWhenIdle();
            Assert.IsTrue(tm.PlayCard(1, card.UID), "解锁后可正常打出（未留下副作用）");
        }

        // ==================== ② 引擎挂起即持锁 + 挂起-续算顺序 ====================

        public void TestAtomicLock_弃牌挂起期间持锁且后续动作不抢先()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var src = OnField(game, Probe("TS_lock4_src"), 1, area);
            var handCard = ToHand(game, Probe("TS_lock4_h", CardCategory.Character), 1);

            var hooks = new AsyncHooks();
            TestGateway.InstallAny(game, hooks);
            var e = ActionEffect("TS_lock4_e",
                (ActionVerb.Discard, new[] { "1", "自己" }),
                (ActionVerb.PlaceCounter, new[] { "时间标志", "1", "自身" }));

            EffectEngine.Instance.ResolveEffect(e, src, null, "");

            Assert.AreEqual(1, hooks.DiscardPending.Count, "已打开弃牌窗等待玩家");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "等待玩家选择期间必须持原子锁");
            Assert.AreEqual(CardZone.Hand, handCard.CurrentZone, "未点击前不得弃牌");
            Assert.AreEqual(0, src.Counters.ContainsKey("时间标志") ? src.Counters["时间标志"] : 0,
                "未点击前**后续动作不得抢先执行**（挂起-续算）");

            hooks.ClickDiscard(handCard.UID);

            Assert.AreEqual(CardZone.Graveyard, handCard.CurrentZone, "玩家选择后弃牌落地");
            Assert.AreEqual(1, src.Counters.ContainsKey("时间标志") ? src.Counters["时间标志"] : 0,
                "随后从断点续算（放标志已执行）");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "续算完成 → 释放原子锁");
        }

        public void TestAtomicLock_封印手牌挂起期间持锁()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var host = OnField(game, Probe("TS_lock5_host"), 1, area);
            var handCard = ToHand(game, Probe("TS_lock5_h", CardCategory.Character), 1);

            var hooks = new AsyncHooks();
            TestGateway.InstallAny(game, hooks);
            var e = ActionEffect("TS_lock5_e", (ActionVerb.Seal, new[] { "手牌", "自身", "" }));

            EffectEngine.Instance.ResolveEffect(e, host, null, "");

            Assert.AreEqual(1, hooks.PickPending.Count, "已打开封印选牌窗");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "等待玩家选择期间持锁");
            Assert.IsFalse(handCard.CurrentZone == CardZone.SealedZone, "未点击前未封印");

            hooks.ClickPick(handCard.UID);

            Assert.AreEqual(CardZone.SealedZone, handCard.CurrentZone, "点击后封印落地");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "续算完成 → 释放");
        }

        public void TestAtomicLock_检索挂起期间持锁()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var src = OnField(game, Probe("TS_lock6_src"), 1, area);
            var deckCard = Probe("TS_lock6_deck", CardCategory.Sorcery);
            var inst = game.CardManager.CreateCardInstance(deckCard, 1);
            inst.CurrentZone = CardZone.Deck;
            game.DeckManager.GetDeckPlayer1().Insert(0, inst);

            var hooks = new AsyncHooks();
            TestGateway.InstallAny(game, hooks);
            var e = ActionEffect("TS_lock6_e", (ActionVerb.Search, new[] { "", "手牌", "", "牌库" }));

            EffectEngine.Instance.ResolveEffect(e, src, null, "");

            Assert.AreEqual(1, hooks.PickPending.Count, "已打开检索选牌窗");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "等待玩家选择期间持锁");
            Assert.IsFalse(inst.CurrentZone == CardZone.Hand, "未点击前未入手");

            hooks.ClickPick(inst.UID);

            Assert.AreEqual(CardZone.Hand, inst.CurrentZone, "点击后加入手牌（检索不是抓牌）");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "续算（含洗牌收尾）完成 → 释放");
        }

        public void TestAtomicLock_可选支付挂起期间持锁()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var src = OnField(game, Probe("TS_lock7_src"), 1, area);
            ProvideMana(game, 1);

            var hooks = new AsyncHooks();
            TestGateway.InstallAny(game, hooks);
            var e = ActionEffect("TS_lock7_e", (ActionVerb.PayOptional, new[] { "1", "0", "1" }));

            EffectEngine.Instance.ResolveEffect(e, src, null, "");

            Assert.AreEqual(1, hooks.NumberPending.Count, "已打开数值输入窗（是否支付）");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "等待玩家选择期间持锁");

            hooks.AnswerNumber(0);   // 不支付

            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "回包后释放");
        }

        /// <summary>【2026-09·A81】多玩家牺牲：先手优先 + **逐位立即落地**，整段期间持续持锁
        /// （后手看得见先手的牺牲已进墓地）。</summary>
        public void TestAtomicLock_多玩家牺牲逐位窗口期间持续持锁()
        {
            var game = NewGame();
            game.TurnManager.FirstPlayerId = 1;
            string area = FirstArea(game);
            var p1a = OnField(game, Probe("TS_lock8_p1a"), 1, area);
            var p1b = OnField(game, Probe("TS_lock8_p1b"), 1, area);
            var p2a = OnField(game, Probe("TS_lock8_p2a"), 2, area);

            var hooks = new AsyncHooks();
            TestGateway.InstallAny(game, hooks);
            var e = ActionEffect("TS_lock8_e", (ActionVerb.SacrificeChoice, new[] { "角色", "每位玩家", "任意" }));

            EffectEngine.Instance.ResolveEffect(e, p1a, null, "");

            Assert.AreEqual(1, hooks.PlayTargetPending.Count, "先问先手玩家");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "第一位玩家选择期间持锁");

            hooks.ClickPlayTarget(p1b.UID);
            Assert.AreEqual(CardZone.Graveyard, p1b.CurrentZone, "先手点击后**立即落地**（后手可见）");
            Assert.AreEqual(1, hooks.PlayTargetPending.Count, "接着问第二位玩家");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "多玩家编排的**整段**期间持续持锁");

            hooks.ClickPlayTarget(p2a.UID);
            Assert.AreEqual(CardZone.Graveyard, p2a.CurrentZone, "后手的选择同样逐位落地");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "全部完成 → 释放");
        }

        // ==================== ③ 联机决策等待持锁 ====================

        public void TestAtomicLock_联机领袖回包期间持锁()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var l1 = OnField(game, LeaderProbe("TS_lock10_a"), 1, area);   // 场上 1 个领袖：无冲突

            // 必须先注入网关：第 2 个领袖**进场瞬间**由 `ZoneManager.OnCardEnteredArea` 自动触发本规则
            var gw = new DeferGateway();
            EffectEngine.Instance.InputGateway = gw;

            var l2 = OnField(game, LeaderProbe("TS_lock10_b"), 1, area);
            Assert.IsTrue(LeaderRule.IsLeader(l2), "前置：探针被识别为领袖");

            Assert.AreEqual(1, gw.PendingCount, "进场超限 → 立即下发牺牲选择请求（等待回包）");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "等待领袖牺牲选择期间必须持原子锁");

            gw.AnswerUid(0, l1.UID);

            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "回包落地 → 释放");
            Assert.AreEqual(CardZone.Graveyard, l1.CurrentZone, "按回包牺牲（不变量恢复至 1 个领袖）");
        }

        public void TestAtomicLock_联机道途回包期间持锁()
        {
            var game = NewGame();
            // 先：印有「至多一个道途」规则的 JC034（道途唯一性只在该声明在场时生效）
            var first = AttachToCouncil(game, Load("JC034_xinshouzhidao"), 1);
            Assert.IsTrue(PathRule.IsPath(first), "前置：JC034 是道途");

            // 必须先注入网关：第 2 张道途**落场瞬间**由 `ZoneManager.OnPostMove` 自动触发本规则
            var gw = new DeferGateway();
            EffectEngine.Instance.InputGateway = gw;

            var second = AttachToCouncil(game, PathProbe("TS_lock11_b"), 1);
            Assert.IsTrue(PathRule.IsPath(second), "前置：探针被识别为道途（子类别）");

            Assert.AreEqual(1, gw.PendingCount, "超限 → 立即下发牺牲选择请求");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "等待道途牺牲选择期间持锁");

            gw.AnswerUid(0, first.UID);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "回包后释放");
            Assert.AreEqual(CardZone.Graveyard, first.CurrentZone, "按回包牺牲");
        }

        public void TestAtomicLock_联机遏制回包期间持锁()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            game.AreaManager.AddPowerMark(areas[0], 2, 1);
            game.AreaManager.AddPowerMark(areas[1], 2, 1);
            var src = OnField(game, Probe("TS_lock12_src"), 1, areas[0]);

            var gw = new DeferGateway();
            EffectEngine.Instance.InputGateway = gw;

            CurbRule.Resolve(EffectEngine.Instance, src, 1, "对手");   // X=1 < 总数 2 → 由被遏制者分配

            Assert.AreEqual(1, gw.PendingCount, "已下发按地区分配请求");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "等待遏制分配回包期间持锁");

            gw.AnswerCurb(0, (areas[0], 1));   // 合法回包：从地区0 移除 1 个
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "回包后释放");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areas[0], 2), "按回包从地区0 移除 1 个");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areas[1], 2), "地区1 不动（未被分配）");
        }

        /// <summary>
        /// 【2026-12-05 回归】被遏制者"主动确认但数量不足"⇒ **不扣标志**，但**必须释放决策持锁**。
        ///
        /// 曾经的缺陷：S06 加的"拒绝落地"分支在 `SuspendChainForInput()` 之后直接 `return`，
        /// 漏了 `ContinuePendingChain()` ⇒ 持锁永不释放，联机上整局卡死（`Pass`/`PlayCard` 全被拒）。
        /// 「不代玩家补量」和「结束本次等待」是两件事，不能一起丢。
        /// </summary>
        public void TestAtomicLock_联机遏制确认不足量拒绝落地但仍释放锁()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            game.AreaManager.AddPowerMark(areas[0], 2, 1);
            game.AreaManager.AddPowerMark(areas[1], 2, 1);
            var src = OnField(game, Probe("TS_lock12b_src"), 1, areas[0]);

            var gw = new DeferGateway();
            EffectEngine.Instance.InputGateway = gw;

            CurbRule.Resolve(EffectEngine.Instance, src, 1, "对手");
            Assert.AreEqual(1, gw.PendingCount, "前置：已下发分配请求");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "前置：等待期间持锁");

            gw.AnswerUids(0, areas[0]);   // 只给地区、不给数量 ⇒ 数量读成 0 ⇒ 主动确认 0 ≠ 目标 1

            Assert.IsFalse(game.TurnManager.IsAtomicLocked,
                "确认不足量也必须释放决策持锁（否则整局卡死：让过/出牌全被拒）");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areas[0], 2), "拒绝落地 ⇒ 一个标志都不动");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areas[1], 2), "拒绝落地 ⇒ 一个标志都不动");
        }

        public void TestAtomicLock_联机预测回包期间持锁()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var src = OnField(game, Probe("TS_lock13_src"), 1, area);

            var gw = new DeferGateway();
            EffectEngine.Instance.InputGateway = gw;

            PredictionRule.Resolve(EffectEngine.Instance, src, 2);

            Assert.IsTrue(gw.PendingCount >= 1, "已下发预测分配请求");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "等待预测分配回包期间持锁");

            gw.AnswerUids(0);   // 全部置底（合法回包）
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "回包后释放");
        }

        public void TestAtomicLock_联机JC119免费打出取目标期间持锁()
        {
            var game = NewGame();
            string area = FirstArea(game);

            // 需要选目标（地区）的免费打出牌：声明 OnSorceryCast 目标＝地区且需要选择
            var tmpl = Probe("TS_lock14_card", CardCategory.Sorcery);
            tmpl.Cost = 0;
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "TS_lock14_e",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>(),
            });
            tmpl._effectsInjected = true;
            Assert.IsTrue(tmpl.GetRequiresTarget(), "前置：该牌需要选目标");

            var card = ToHand(game, tmpl, 1);

            var gw = new DeferGateway();
            EffectEngine.Instance.InputGateway = gw;

            game.TurnManager.EnqueueFreePlay(1, card.UID);
            game.TurnManager.ProcessQueuedFreePlays();

            Assert.AreEqual(1, gw.PendingCount, "免费打出取目标经网关回环");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "等待目标回包期间持锁");

            gw.AnswerUid(0, area);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "回包后释放（随即走正常打出流程）");
        }

        // ==================== ④ 打出卡原子段 ====================

        public void TestAtomicLock_PlayCard打出期间持锁_结束后释放()
        {
            var game = NewGame();
            ProvideMana(game, 1);
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = 1;
            var card = MakePlayableCard(game, 1, "TS_lock15_card");

            bool lockedAtPlayedEvent = false;
            tm.OnCardPlayed += (pid, uid, target) => { lockedAtPlayedEvent = tm.IsAtomicLocked; };

            Assert.IsTrue(tm.PlayCard(1, card.UID), "前置：可正常打出");
            Assert.IsTrue(lockedAtPlayedEvent, "打出卡的原子段覆盖「入堆叠 + 广播打出事件」全过程");
            Assert.IsFalse(tm.IsAtomicLocked, "打出结束后（无模态窗）释放原子锁");
        }

        public void TestAtomicLock_PlayCard早退不泄漏锁()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = 1;

            // ① 未找到实例
            Assert.IsFalse(tm.PlayCard(1, "不存在的UID"), "找不到卡 → 拒绝");
            Assert.IsFalse(tm.IsAtomicLocked, "早退不得留下原子锁（①）");

            // ② 费用不足（1 费卡 + 无资产）
            var costly = Probe("TS_lock16_cost", CardCategory.Sorcery);
            costly.Cost = 2;
            var inst = ToHand(game, costly, 1);
            Assert.IsFalse(tm.PlayCard(1, inst.UID), "费用不足 → 拒绝");
            Assert.IsFalse(tm.IsAtomicLocked, "早退不得留下原子锁（费用不足）");
            Assert.AreEqual(CardZone.Hand, inst.CurrentZone, "拒绝后卡仍在手牌");

            // ③ 目标地区不存在（角色卡落点非法）
            var charTmpl = Probe("TS_lock16_char", CardCategory.Character);
            var ch = ToHand(game, charTmpl, 1);
            Assert.IsFalse(tm.PlayCard(1, ch.UID, "不存在的地区"), "目标地区非法 → 拒绝");
            Assert.IsFalse(tm.IsAtomicLocked, "早退不得留下原子锁（目标非法）");
        }

        // ==================== ⑤ 激活（宣布使用效果）原子段 ====================

        private static EffectData ActivationEffect(string id)
            => new EffectData
            {
                EffectId = id,
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速行动",
                Cost = 0,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>(),
            };

        public void TestActivationChoice_普通能力越窗不发出选择请求()
        {
            var game = NewGame();
            var turn = game.TurnManager;
            var gateway = TestGateway.InstallAny(game, new Script.Tests.PendingGateway());
            var template = Probe("TS_action_window_probe");
            var ability = ActivationEffect("TS_action_window_select");
            ability.ActivateWindow = "";
            ability.NeedsAreaTarget = true;
            template.EffectDataList.Add(ability);
            var source = OnField(game, template, 2, FirstArea(game));
            turn.FirstPlayerId = 1;
            turn.EnterPhase(global::TurnManager.TurnPhase.ActionFirst);
            turn.Pass(1);

            Assert.IsFalse(game.PlayerActionService.ResolveActivationActivator(2, source, ability, out _, out _));
            var attempt = turn.ActivateAbilityWithChoicesAsync(2, source.UID, ability.EffectId, null, -1);
            Assert.IsTrue(attempt.IsCompletedSuccessfully && !attempt.Result);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsFalse(turn.IsAtomicLocked);

            ability.ActivateWindow = "快速";
            Assert.IsTrue(game.PlayerActionService.ResolveActivationActivator(2, source, ability, out _, out _));
            game.StackManager.Push(new StackEntry(1, "不能被响应") { NonResponsiveCoreEntry = true });
            Assert.IsFalse(game.PlayerActionService.ResolveActivationActivator(2, source, ability, out _, out _));
        }

        public void TestAtomicLock_激活入堆叠期间持锁_结束后释放()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var tmpl = Probe("TS_lock17_unit");
            tmpl.EffectDataList.Add(ActivationEffect("TS_lock17_e"));
            tmpl._effectsInjected = true;
            var unit = OnField(game, tmpl, 1, area);
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = 1;

            bool lockedAtStackPush = false;
            game.StackManager.OnStackChanged += () => { lockedAtStackPush = tm.IsAtomicLocked; };

            EffectEngine.Instance.ActivateAbility(unit, tmpl.EffectDataList[0], null, -1);

            Assert.AreEqual(1, game.StackManager.Entries.Count, "前置：激活应入堆叠");
            Assert.IsTrue(lockedAtStackPush, "「宣布使用效果」的原子段覆盖代价支付 → 入堆叠全程");
            Assert.IsFalse(tm.IsAtomicLocked, "入堆叠完成后释放");
        }

        public void TestAtomicLock_激活早退不泄漏锁()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var tmpl = Probe("TS_lock18_unit");
            tmpl.EffectDataList.Add(ActivationEffect("TS_lock18_e"));
            tmpl._effectsInjected = true;
            var unit = OnField(game, tmpl, 1, area);
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = 1;

            // ① 费用不足（费用 > 可用）→ 早退
            var costly = Probe("TS_lock18_cost");
            var costlyE = ActivationEffect("TS_lock18_cost_e");
            costlyE.Cost = 99;
            costly.EffectDataList.Add(costlyE);
            costly._effectsInjected = true;
            var unit2 = OnField(game, costly, 1, area);
            EffectEngine.Instance.ActivateAbility(unit2, costly.EffectDataList[0], null, -1);
            Assert.IsFalse(tm.IsAtomicLocked, "激活早退（费用不足）不得留下原子锁");

            // ② 缺少必需目标 → 早退
            var needTarget = Probe("TS_lock18_need");
            var needE = ActivationEffect("TS_lock18_need_e");
            needE.Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true };
            needTarget.EffectDataList.Add(needE);
            needTarget._effectsInjected = true;
            var unit3 = OnField(game, needTarget, 1, area);
            EffectEngine.Instance.ActivateAbility(unit3, needTarget.EffectDataList[0], null, -1);
            Assert.IsFalse(tm.IsAtomicLocked, "激活早退（缺目标）不得留下原子锁");
        }

        // ==================== ⑥ 恢复步骤手牌上限弃牌 ====================

        public void TestAtomicLock_恢复步骤弃牌等待期间持锁()
        {
            var game = NewGame();
            var tm = game.TurnManager;

            // 手牌超上限 2 张（HandLimit=7）
            while (tm.GetHandOf(1).Count <= tm.HandLimit + 1)
                ToHand(game, Probe($"TS_lock19_h{tm.GetHandOf(1).Count}", CardCategory.Character), 1);
            Assert.IsTrue(tm.GetHandOf(1).Count > tm.HandLimit, "前置：手牌超上限");

            var hooks = new AsyncHooks();
            TestGateway.InstallAny(game, hooks);

            tm.EnterPhase(global::TurnManager.TurnPhase.EndRecover);

            Assert.IsTrue(hooks.DiscardLimitPending.Count >= 1 || hooks.DiscardPending.Count >= 1,
                "恢复步骤·手牌上限弃牌应弹窗询问玩家");
            Assert.IsTrue(tm.IsAtomicLocked, "恢复步骤弃牌等待玩家选择期间必须持原子锁");

            // 【2026-11-03】手牌上限弃牌必须**显式自报用途**：客户端只认这个值决定是否走
            // "弃牌专用文案 + 确认瞬间本地摘手牌"。DQ029「从手牌选一张放置」的形状与它完全同形
            //（强制恰好 1 张 SelectHandCards），所以用途标记是唯一可靠的区分手段。
            Assert.IsTrue(hooks.DiscardLimitPending.Count >= 1, "手牌上限弃牌应走 SelectHandCards 多选窗");
            Assert.IsNotNull(hooks.DiscardLimitPending[0].Req, "桩应保留原始请求");
            Assert.AreEqual(Script.Net.ChoiceRequest.HandCardsPurposes.HandLimitDiscard,
                hooks.DiscardLimitPending[0].Req.HandCardsPurpose,
                "手牌上限弃牌的用途必须是 HandLimitDiscard");

            // 依次点掉全部待弃（【2026-10-20】一窗选够 N 张 ⇒ 通常一次点完）
            int guard = 0;
            while ((hooks.DiscardLimitPending.Count > 0 || hooks.DiscardPending.Count > 0) && guard++ < 10)
                hooks.ClickDiscard(null);

            Assert.IsFalse(tm.IsAtomicLocked, "弃牌完成（含帧同步等待）→ 释放原子锁");
            Assert.IsTrue(tm.GetHandOf(1).Count <= tm.HandLimit, "手牌已回到上限内");
        }
    }
}
