using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 记录型网关桩：把收到的每个请求按顺序记下来，并按 <see cref="Answer"/> 同步答复。
    /// 与本项目既有 `ChoiceProbe` 的区别：这里只关心**请求种类与顺序**（判"两个窗谁先弹"），
    /// 不需要归因字段；答复一律同步完成，故触发流程会在调用栈内跑完，断言不需要泵帧。
    /// </summary>
    internal sealed class RecordingGateway : IInputGateway
    {
        public readonly List<ChoiceRequest> Requests = new List<ChoiceRequest>();

        /// <summary>同步答复器；未设置时按"取消"回应（fail-closed）。</summary>
        public Func<ChoiceRequest, ChoiceResult> Answer;

        /// <summary>
        /// 【挂起集合】这些种类的请求**不即时答复**，改由用例显式 <see cref="Release"/> 回包。
        ///
        /// 为什么必须有：真机上触发排序窗要等**网络回包**才继续，而死亡流程（广播→进墓地）
        /// 在回包之前就走完了——"控制者被重置为拥有者"发生在排序窗打开**之后**。
        /// 若测试桩同步答复，整条流程会挤在 `ResolveDeath` 的广播调用栈内跑完，
        /// 此时 `Source.ControllerId` 还没被重置 ⇒ 有 bug 的实现也能通过（守不住）。
        /// </summary>
        public readonly HashSet<ChoiceRequest.Kind> DeferKinds = new HashSet<ChoiceRequest.Kind>();

        private readonly Dictionary<ChoiceRequest.Kind, TaskCompletionSource<ChoiceResult>> _pending
            = new Dictionary<ChoiceRequest.Kind, TaskCompletionSource<ChoiceResult>>();

        /// <summary>该种请求当前是否挂起等待回包。</summary>
        public bool IsPending(ChoiceRequest.Kind kind) => _pending.ContainsKey(kind);

        /// <summary>给挂起的窗口回包（`kind` 未挂起则什么都不做）。</summary>
        public void Release(ChoiceRequest.Kind kind, ChoiceResult result = null)
        {
            if (!_pending.TryGetValue(kind, out var tcs)) return;
            _pending.Remove(kind);
            tcs.TrySetResult(result ?? new ChoiceResult());
        }

        public Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
        {
            Requests.Add(req);
            if (req != null && DeferKinds.Contains(req.RequestKind))
            {
                var tcs = new TaskCompletionSource<ChoiceResult>();
                _pending[req.RequestKind] = tcs;
                return tcs.Task;
            }
            var res = Answer != null ? Answer(req) : new ChoiceResult { Cancelled = true };
            return Task.FromResult(res);
        }

        public bool Has(ChoiceRequest.Kind kind)
        {
            foreach (var r in Requests) if (r.RequestKind == kind) return true;
            return false;
        }

        public int IndexOf(ChoiceRequest.Kind kind)
        {
            for (int i = 0; i < Requests.Count; i++) if (Requests[i].RequestKind == kind) return i;
            return -1;
        }

        public ChoiceRequest First(ChoiceRequest.Kind kind)
        {
            foreach (var r in Requests) if (r.RequestKind == kind) return r;
            return null;
        }

        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var r in Requests)
            {
                if (sb.Length > 0) sb.Append(" → ");
                sb.Append(r.RequestKind);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 【批4·2026-11-12 用户实测·第 2 条】XQ008 结算期内收集到的触发**不得**另开排序窗。
    ///
    /// 场景（用户原话）："以 XQ012 为目标结算 XQ008，弹出是否放置标记的窗口同时弹出了 XQ012 的触发排序窗"。
    /// 结构：XQ008 的第一个动作 `Destroy` **同步**收集了 XQ012 的死亡触发，而 XQ008 自己还有一条
    /// 可选动作（"若因此效果消灭的角色是吸血鬼，你可以…放置势力标志"）要问玩家。
    /// 旧实现只看"批次未关 / 阶段在飞"，两者都不满足 ⇒ 触发阶段当场开窗，与可选动作窗**并发**。
    ///
    /// 守门判据：**可选动作窗（`ForceChoice`）必须早于触发排序窗（`SelectTriggerOrder`）**，
    /// 且期间不得并发（＝排序窗不能出现在可选动作窗之前）。
    /// </summary>
    public class XQ008TriggerBufferTests : TestRunner
    {
        private static bool WaitUntil(Func<bool> cond, int timeoutMs = 3000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (cond()) return true;
                System.Threading.Thread.Sleep(5);
            }
            return cond();
        }

        /// <summary>装配：P2 的 XQ012（吸血鬼，带死亡触发）在场；P1 打出 XQ008 指向它。</summary>
        private static (GameInitializer Game, CardInstance Victim, CardInstance Sorcery, RecordingGateway Gw)
            Setup()
        {
            var game = XqLcFixRig.NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var victim = XqLcFixRig.OnField(game, XqLcFixRig.Load("XQ012_baozaoxuepu"), 2, areas[0]);
            var sorcery = game.CardManager.CreateCardInstance(XqLcFixRig.Load("XQ008_yindanbaotou"), 1);

            var gw = new RecordingGateway();
            gw.Answer = req =>
            {
                switch (req.RequestKind)
                {
                    case ChoiceRequest.Kind.ForceChoice:
                        return new ChoiceResult { SelectedUid = EffectEngine.DirectAskYesUid };   // 放标志
                    case ChoiceRequest.Kind.SelectPlayer:
                        return new ChoiceResult { SelectedPlayerId = req.OptionPlayerIds.Count > 0 ? req.OptionPlayerIds[0] : 1 };
                    case ChoiceRequest.Kind.SelectTriggerOrder:
                        return new ChoiceResult();   // 不指定顺序 ⇒ 全部按默认顺序入堆栈
                    default:
                        return new ChoiceResult();
                }
            };
            game.TurnManager.InputGateway = gw;
            game.EffectEngine.InputGateway = gw;
            return (game, victim, sorcery, gw);
        }

        /// <summary>可选动作窗必须先于触发排序窗（反向验证：去掉缓冲 ⇒ 触发排序窗跑到前面）。</summary>
        [Scenario("SCN-XQ008-1-PENDING-STILL-ON-STACK")]
        public void TestXQ008_结算期死亡触发不得先于可选动作开窗()
        {
            var (game, victim, sorcery, gw) = Setup();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var areaUid = areas[0];

            game.EffectEngine.ResolveSorcery(sorcery, victim.UID);
            WaitUntil(() => gw.Has(ChoiceRequest.Kind.SelectTriggerOrder));

            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone,
                "前置：XQ008 应消灭目标（否则本用例测不到结算期收集）");

            int atAsk = gw.IndexOf(ChoiceRequest.Kind.ForceChoice);
            int atOrder = gw.IndexOf(ChoiceRequest.Kind.SelectTriggerOrder);
            Assert.IsTrue(atAsk >= 0, "XQ008 是吸血鬼 ⇒ 必须问『是否放置势力标志』（没有这一步，本判据无意义）");
            Assert.IsTrue(atOrder >= 0, "XQ012 的死亡触发必须仍然入排序窗（缓冲不是吞掉）");
            Assert.IsTrue(atAsk < atOrder,
                $"可选动作窗必须早于触发排序窗（实际顺序：{gw.Describe()}）——两窗并发正是用户报的形状");

            // 一并在这一步确认"缓冲不是吞掉"：触发排序结束后它必须真的入过堆栈/结算过。
            Assert.IsTrue(gw.Has(ChoiceRequest.Kind.SelectPlayer),
                $"死亡触发『目标玩家弃一张手牌』必须在排序后问目标玩家（实际顺序：{gw.Describe()}）");
        }

        /// <summary>
        /// 【第 3 条】可选动作真的落地：地区上必须多出一枚 P1 势力标志。
        /// 没有这条，"缓冲"只要把整段结算跳过去也能让上一条绿。
        /// </summary>
        public void TestXQ008_可选动作必须真的放下势力标志()
        {
            var (game, victim, sorcery, gw) = Setup();
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            int before = game.AreaManager.GetMarks(areaUid).p1;

            game.EffectEngine.ResolveSorcery(sorcery, victim.UID);
            WaitUntil(() => gw.Has(ChoiceRequest.Kind.SelectTriggerOrder));

            int after = game.AreaManager.GetMarks(areaUid).p1;
            Assert.AreEqual(before + 1, after,
                $"『吸血鬼 ⇒ 在其所在地区放置一个本方势力标志』必须真的落地（{before} → {after}）");
        }

        /// <summary>
        /// 【第 3 条】"XQ008 放置势力标志后没有刷新地区 UI"（用户补充口径：**让过后**才刷新）。
        ///
        /// 势力标志只活在服务端 `AreaManager._marks` 里（不是卡节点 ⇒ 不参与任何"卡节点重建"），
        /// 客户端完全靠快照的 `AreaMarks` 重画。所以"放完不刷新"只可能是**没有在那一刻推快照**：
        /// 服务端状态改了，屏幕上还是旧值，直到下一次任意推送（用户说的"让过后"）。
        ///
        /// 判据：**在结算体之内**（`EE.IsResolvingEffect == true`）必须已经发生过一次结算推送，
        /// 且那一刻的势力标志已经是新值。"结算收尾再推"不算——那正是用户看到"让过才刷新"的形状。
        /// </summary>
        public void TestXQ008_放置势力标志当刻即推快照()
        {
            var (game, victim, sorcery, gw) = Setup();
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            int before = game.AreaManager.GetMarks(areaUid).p1;

            // 模拟 `MatchHost` 的订阅：每次"结算完成推送"都当成一次真正的快照下发，
            // 把它**当刻**能读到的地区标记记下来（＝客户端这一帧会渲染出的值）。
            int pushesDuringResolve = 0, bestMark = before;
            Action witness = () =>
            {
                int now = game.AreaManager.GetMarks(areaUid).p1;
                if (game.EffectEngine.IsResolvingEffect)
                {
                    pushesDuringResolve++;
                    if (now > bestMark) bestMark = now;
                }
            };
            game.TurnManager.OnAsyncSettlementCompleted += witness;
            try
            {
                game.EffectEngine.ResolveSorcery(sorcery, victim.UID);
                WaitUntil(() => gw.Has(ChoiceRequest.Kind.SelectTriggerOrder));
            }
            finally { game.TurnManager.OnAsyncSettlementCompleted -= witness; }

            Assert.AreEqual(before + 1, game.AreaManager.GetMarks(areaUid).p1, "前置：标志必须真的放下（否则本判据无意义）");
            Assert.IsTrue(bestMark > before,
                $"放置势力标志的那一刻必须推一次快照，且推出去的已经是新值（实际：结算体内共推送 {pushesDuringResolve} 次，"
                + $"其中标记最新值 {bestMark}，起始 {before}）——用户口径：旧实现在『让过』之后才刷新");
        }
    }

    /// <summary>
    /// 【批4·2026-11-12 用户实测·第 4 条】夺控来的卡死亡时，**决策权归当前控制者**。
    ///
    /// 用户原话："修改后获得对手的 XQ012 控制权，XQ012 死亡，我方把 XQ012 效果加入堆叠，
    /// 变成了由对手选择哪个玩家弃牌"。
    /// 根因：`TriggerChooserSeat` 先读**活的** `Source.ControllerId`，而死亡触发在**卡已进墓地之后**才问玩家，
    /// 进墓地会把控制者重置成拥有者 ⇒ "由谁选择目标玩家"被算回敌方。
    /// 判据：`SelectPlayer` 请求必须发给 P1（控制者），且**不得**发给 P2。
    /// </summary>
    public class TriggerChooserControllerTests : TestRunner
    {
        private static bool WaitUntil(Func<bool> cond, int timeoutMs = 3000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (cond()) return true;
                System.Threading.Thread.Sleep(5);
            }
            return cond();
        }

        public void Test夺控卡死亡_目标玩家选择权归控制者()
        {
            var game = XqLcFixRig.NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var card = XqLcFixRig.OnField(game, XqLcFixRig.Load("XQ012_baozaoxuepu"), 2, areas[1]);
            Assert.AreEqual(2, card.OwnerId, "前置：XQ012 的拥有者是 P2");

            game.ZoneManager.MoveToArea(card, areas[0], 1);   // 「命令」夺控：控制者改成 P1
            Assert.AreEqual(1, card.ControllerId, "前置：夺控后控制者是 P1");

            var gw = new RecordingGateway();
            // 🔴 排序窗**必须挂起**：真机上它等网络回包，而死亡流程在回包之前就走到"进墓地"
            // （`ZoneManager.MoveToGraveyard` 里 `TransferOwnership(card, OwnerId)` 把控制者重置成 P2）。
            // 同步答复会把整条流程挤进广播调用栈 ⇒ 那一刻控制者还是 P1 ⇒ 有 bug 的实现也能绿。
            gw.DeferKinds.Add(ChoiceRequest.Kind.SelectTriggerOrder);
            gw.Answer = req =>
            {
                if (req.RequestKind == ChoiceRequest.Kind.SelectPlayer)
                    return new ChoiceResult { SelectedPlayerId = req.PlayerId };
                if (req.RequestKind == ChoiceRequest.Kind.SelectHandCard)
                    return new ChoiceResult { Cancelled = true };       // 弃牌窗：本例不关心弃哪张
                return new ChoiceResult();
            };
            game.TurnManager.InputGateway = gw;
            game.EffectEngine.InputGateway = gw;

            game.CardManager.ResolveDeath(card, CardManager.DeathCause.Destroy);

            // ===== 真机时序的重现：排序窗已开、死亡流程已走完，卡已在墓地且控制者归拥有者 =====
            Assert.IsTrue(gw.IsPending(ChoiceRequest.Kind.SelectTriggerOrder),
                $"前置：死亡触发应开出排序窗并挂起（实际：{gw.Describe()}）");
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "前置：死亡流程已走完（卡已在墓地）");
            Assert.AreEqual(2, card.ControllerId,
                "前置：进墓地会把控制者重置成拥有者 P2 —— 这正是原实现的错误来源");

            gw.Release(ChoiceRequest.Kind.SelectTriggerOrder);      // 玩家「按默认顺序入栈」
            WaitUntil(() => gw.Has(ChoiceRequest.Kind.SelectPlayer));

            var pick = gw.First(ChoiceRequest.Kind.SelectPlayer);
            Assert.IsNotNull(pick, $"死亡触发『目标玩家弃一张手牌』应在排序后问目标玩家（实际：{gw.Describe()}）");
            Assert.AreEqual(1, pick.PlayerId,
                "夺控来的卡死亡时，『由谁指定目标玩家』必须是**当前控制者 P1**，不是拥有者 P2"
                + $"（实际：{gw.Describe()}）");
            foreach (var r in gw.Requests)
                Assert.AreNotEqual(2, r.PlayerId,
                    $"夺控卡触发的任何决策都不得推给拥有者 P2（实际顺序：{gw.Describe()}）");

            var order = gw.First(ChoiceRequest.Kind.SelectTriggerOrder);
            if (order != null)
                Assert.AreEqual(1, order.PlayerId, "触发排序窗同样属于控制者 P1");
        }
    }

    /// <summary>
    /// 【批4·2026-11-12 用户实测·第 1 条】"两个领袖同时在场的开窗要优先于触发弹出"。
    ///
    /// 结构：`MoveToArea` 里"进场/移动触发收集"在"规则性钩子（领袖唯一性）"**之前**，
    /// 旧实现会在收集的瞬间就开触发排序窗 ⇒ 排序窗与领袖牺牲窗并发/抢先。
    /// 修法：`ZoneManager.MoveToArea` 用触发收集批次包住这段，`LeaderRule` 在异步问答期间再持一层。
    ///
    /// 判据：同一张入场卡既触发"进场触发"又触发"领袖超限"时，
    /// **领袖选择窗（`SelectTarget`＋文案含"领袖"）必须先于触发排序窗**。
    /// </summary>
    public class LeaderWindowPriorityTests : TestRunner
    {
        private static bool WaitUntil(Func<bool> cond, int timeoutMs = 3000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (cond()) return true;
                System.Threading.Thread.Sleep(5);
            }
            return cond();
        }

        /// <summary>探针：既是【领袖】，又带一条进场触发（`EnterTrigger`）。</summary>
        private static PlayerCardData LeaderWithEntryTrigger(string uid)
        {
            var tmpl = XqLcFixRig.Probe(uid, category: CardCategory.Character);
            // 【领袖】＝固有持续授予（`HasInherentKeyword` 读 `ContinuousGrants`）
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_leader",
                Timing = EffectTiming.Continuous,
                ContinuousGrants = new Godot.Collections.Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "领袖" },
                },
            });
            // 进场触发（无需选目标，避免候选缺失导致不入堆栈）
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_entry",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Godot.Collections.Array<string> { "1", "自己" } },
                },
            });
            return tmpl;
        }

        public void TestLeader_牺牲窗必须早于触发排序窗()
        {
            var game = XqLcFixRig.NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var a = XqLcFixRig.OnField(game, LeaderWithEntryTrigger("TS_leader_A"), 1, areas[0]);

            var gw = new RecordingGateway();
            gw.Answer = req =>
            {
                if (req.RequestKind == ChoiceRequest.Kind.SelectTarget
                    && req.Prompt != null && req.Prompt.Contains("领袖", StringComparison.Ordinal))
                    return new ChoiceResult { SelectedUid = a.UID };    // 牺牲 A（原有那个）
                if (req.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
                    return new ChoiceResult();                          // 默认顺序入堆栈
                return new ChoiceResult();
            };
            game.TurnManager.InputGateway = gw;
            game.EffectEngine.InputGateway = gw;

            // B 从**非争夺区**进场（`EnterTrigger` 会发），同时夺控给 P1 ⇒ 领袖超限
            var bTmpl = LeaderWithEntryTrigger("TS_leader_B");
            var b = game.CardManager.CreateCardInstance(bTmpl, 2);
            game.ZoneManager.MoveToArea(b, areas[0], 1);

            WaitUntil(() => gw.Has(ChoiceRequest.Kind.SelectTriggerOrder));

            int atLeader = -1;
            for (int i = 0; i < gw.Requests.Count; i++)
            {
                var r = gw.Requests[i];
                if (r.RequestKind == ChoiceRequest.Kind.SelectTarget
                    && r.Prompt != null && r.Prompt.Contains("领袖", StringComparison.Ordinal))
                { atLeader = i; break; }
            }
            int atOrder = gw.IndexOf(ChoiceRequest.Kind.SelectTriggerOrder);

            Assert.IsTrue(atLeader >= 0, $"P1 场上两个领袖 ⇒ 必须弹牺牲窗（实际：{gw.Describe()}）");
            Assert.IsTrue(atOrder >= 0, $"B 的进场触发必须仍然开排序窗（实际：{gw.Describe()}）");
            Assert.IsTrue(atLeader < atOrder,
                $"领袖牺牲窗必须早于触发排序窗（实际顺序：{gw.Describe()}）——用户口径：先选完牺牲的领袖，才轮得到触发排序");

            Assert.AreEqual(CardZone.Graveyard, a.CurrentZone, "玩家选了 A ⇒ 牺牲 A");
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone, "B 应保留");
        }

        /// <summary>
        /// 【第 1 条·用户补充口径 2026-11-12】"领袖**阻塞进程**：没选择牺牲的领袖，游戏不推进，
        /// 有触发也**延后**触发"。
        ///
        /// 判据（在领袖窗**挂起不答**的这段时间里）：
        ///  ① `TurnManager.IsAtomicLocked == true` —— 原子锁成立才真的"不推进"（让过/出牌/激活都被拒）；
        ///  ② 触发排序窗**一条都不许出现** —— 有触发也只能延后；
        ///  ③ 答完之后：牺牲落地、原子锁释放、触发排序窗才出现。
        ///
        /// 为什么必须挂起而不是同步答复：同步答复时整条链路会在 `MoveToArea` 的调用栈内跑完，
        /// "窗口开着的那段时间"根本不存在 ⇒ ①② 恒真、无从验证（同第 4 条踩过的坑）。
        /// </summary>
        public void TestLeader_牺牲窗未答前游戏不得推进且触发延后()
        {
            var game = XqLcFixRig.NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var a = XqLcFixRig.OnField(game, LeaderWithEntryTrigger("TS_leader_A"), 1, areas[0]);

            var gw = new RecordingGateway();
            gw.DeferKinds.Add(ChoiceRequest.Kind.SelectTarget);     // 领袖牺牲窗：挂起，等用例显式回包
            gw.Answer = req => new ChoiceResult();                  // 其余（触发排序）一律默认顺序
            game.TurnManager.InputGateway = gw;
            game.EffectEngine.InputGateway = gw;

            var b = game.CardManager.CreateCardInstance(LeaderWithEntryTrigger("TS_leader_B"), 2);
            game.ZoneManager.MoveToArea(b, areas[0], 1);            // 夺控给 P1 ⇒ 领袖超限 + B 的进场触发

            Assert.IsTrue(gw.IsPending(ChoiceRequest.Kind.SelectTarget),
                $"前置：领袖牺牲窗必须已开并挂起（实际：{gw.Describe()}）");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked,
                "领袖窗未答时必须持原子锁 —— 用户口径『没选择牺牲的领袖游戏不推进』（否则对手还能让过/出牌）");
            Assert.IsFalse(gw.Has(ChoiceRequest.Kind.SelectTriggerOrder),
                $"领袖窗未答前**不得**弹触发排序窗（实际：{gw.Describe()}）——用户口径『有触发也延后触发』");
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "前置：还没选 ⇒ 两个领袖都还在场");

            gw.Release(ChoiceRequest.Kind.SelectTarget, new ChoiceResult { SelectedUid = a.UID });
            WaitUntil(() => gw.Has(ChoiceRequest.Kind.SelectTriggerOrder));

            Assert.AreEqual(CardZone.Graveyard, a.CurrentZone, "答完后牺牲才落地（选的是 A）");
            Assert.IsTrue(gw.Has(ChoiceRequest.Kind.SelectTriggerOrder),
                $"答完后被延后的触发必须补开排序窗（实际：{gw.Describe()}）——延后 ≠ 吞掉");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "选择落地后原子锁必须释放，否则整局再也推进不了");
        }
    }
}
