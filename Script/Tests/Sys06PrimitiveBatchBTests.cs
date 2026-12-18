using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【B4-1 挂起原语·独立节点批（JZ/XG/TK）·2026-11-26】
    /// 与 <see cref="Sys06PrimitiveBatchTests"/> 同一批的另一半：覆盖施工队列第 14 项里
    /// JZ／XG／TK 三包的独立节点。写法同前 —— **真实链路 + 状态断言**，不写纯字段题。
    /// </summary>
    public class Sys06PrimitiveBatchBTests : TestRunner
    {
        private static EffectData Find(PlayerCardData t, string id)
        {
            foreach (var e in t.EffectDataList) if (e.EffectId == id) return e;
            Assert.IsTrue(false, "缺效果 " + id);
            return null;
        }

        private static List<StackEffectInstance> Collect(
            GameInitializer g, GameEvent evt, TriggerContext ctx, params CardInstance[] cards)
        {
            var bus = new GameEventBus();
            var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => cards.ToList(),
                RunTriggerPhase = list => found.AddRange(list),
            };
            bus.Emit(evt, ctx);
            return found;
        }

        private static int TokenCount(GameInitializer g, string area, string tokenUid, int pid)
            => g.ZoneManager.GetZoneCards(CardZone.AreaZone, pid, area)
                .Count(c => c != null && c.PlayerTemplate?.UID == tokenUid);

        // ==================== ① JZ004 横置把本方角色移到另一个地区 ====================

        /// <summary>
        /// 判别力：把 `NeedsAreaTarget` 去掉 ⇒ 移动没有落点（`Move` 的 Args 是"目标"，落点靠 targetAreaId）；
        /// 把目标限制从"本方"改成不限 ⇒ 敌方角色也能被移走 → 红。
        /// </summary>
        [Scenario("SCN-JZ004-MOVE-FRIENDLY")]
        public void TestJZ004_横置移动本方角色到另一个地区()
        {
            var g = BtFixture.Game();
            string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);
            var tmpl = JzWmFixture.Load("JZ", "JZ004_chuansongmen");
            var e = Find(tmpl, "JZ004_1_MoveLocalFriendlyToAnotherArea");

            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing, "行动能力＝激活类");
            Assert.AreEqual("行动", e.ActivateWindow, "只能在行动窗口发动");
            Assert.AreEqual("横置本角色", e.ActivateCondition, "横置**本附属自身**是代价");
            Assert.IsTrue(e.NeedsAreaTarget, "另需选定目标地区");
            Assert.AreEqual(ActionVerb.Move, e.Actions[0].Verb, "动作＝移动");

            // 行为：结附到 a0 后，把本方角色移到 a1
            var att = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(att, null, a0);
            var mine = JzWmFixture.Field(g, JzWmFixture.Probe("p_j4_ally"), 1, 0);
            string before = mine.ZoneDetailId;

            EffectEngine.Instance.ResolveEffect(e, att, mine, a1);
            Assert.AreEqual(a1, mine.ZoneDetailId, "★本方角色必须真的被移到选定的另一个地区");
            Assert.AreNotEqual(before, mine.ZoneDetailId, "★地区确实变了（不是原地不动）");
        }

        // ==================== ② JZ016_3 准备步骤生成本地区仙灵斗士 ====================

        /// <summary>判别力：把 `Timing` 从 `OnTurnStarted` 改成别的时机 ⇒ 准备步骤收集不到 → 红。</summary>
        [Scenario("SCN-JZ016-PREP-TOKEN")]
        public void TestJZ016_准备步骤生成本地区仙灵斗士()
        {
            var g = BtFixture.Game();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = JzWmFixture.Load("JZ", "JZ016_xianhoutaitanniya");
            var card = JzWmFixture.Field(g, tmpl, 1, 0);
            const string eid = "JZ016_3_PrepareCreateFairyWarrior";

            var got = Collect(g, GameEvent.OnTurnStarted, new TriggerContext { TriggeringPlayerId = 1 }, card);
            var entry = got.FirstOrDefault(x => x.EffectDataRef?.EffectId == eid);
            Assert.IsNotNull(entry, "★准备步骤（`OnTurnStarted`）必须收集到这条触发");

            EffectEngine.Instance.ResolveEffect(Find(tmpl, eid), card, null, card.ZoneDetailId);
            Assert.AreEqual(1, TokenCount(g, card.ZoneDetailId, "TK006_xianlingdoushi", 1),
                "★本地区必须生成一个仙灵斗士指示物");
        }

        /// <summary>
        /// 【JZ016·2026-11-27 反馈核查】「在**本地区**生成」必须钉住**触发那一刻**的地区。
        ///
        /// 上面那条用例是**手工 `ResolveEffect`**（不经过触发收集、不经过堆叠），所以来源永远"就在场上"，
        /// 扫不到真机上的缺陷：准备步骤触发入栈后，来源可能在结算前离场（被牺牲/消灭）或换到另一个地区，
        /// 结算时 `source.ZoneDetailId` 已经不是触发时的地区 ⇒ 旧的「本地区」实现把落点取成空串或新地区，
        /// 指示物静默丢失或落错地方。
        ///
        /// 判别力：`TriggerRegistry` 不抓 `SourceAreaAtTrigger`（或 `ResolveStackTop` 不把它下发 /
        /// `ResolveGenerateToken` 不消费）⇒ **主例与「入栈后换地区」两段同时红**。
        /// </summary>
        [Scenario("SCN-JZ016-SOURCE-AREA-SNAPSHOT")]
        public void TestJZ016_准备步骤入栈后被牺牲仍在触发地区生成()
        {
            const string token = "TK006_xianlingdoushi";
            const string eid = "JZ016_3_PrepareCreateFairyWarrior";

            // ① 基线：来源留场 ⇒ 正常在本地区生成 1 个（保证"快照"没把常规路径改坏）
            {
                var g = BtFixture.Game();
                string a0 = JzWmFixture.Area(g, 0);
                var card = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ016_xianhoutaitanniya"), 1, 0);
                EmitPrepareStep(g);
                Assert.IsNotNull(EntryOf(g, card), "基线：准备步骤触发必须经生产入口（收集→排序→入栈）进堆叠");
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, TokenCount(g, a0, token, 1), "基线：来源留场时就落在本地区");
            }

            // ② 主例：入栈后被牺牲 ⇒ 仍落在**触发那一刻**的地区
            {
                var g = BtFixture.Game();
                string a0 = JzWmFixture.Area(g, 0);
                var card = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ016_xianhoutaitanniya"), 1, 0);

                EmitPrepareStep(g);
                var entry = EntryOf(g, card);
                Assert.IsNotNull(entry, "准备步骤触发必须经生产入口（收集→排序→入栈）进堆叠");
                Assert.AreEqual(eid, entry.EffectDataEffect?.EffectId, "入栈的正是准备步骤那条");
                Assert.AreEqual(a0, entry.StackEffect?.SourceAreaAtTrigger,
                    "★入栈那一刻就要把触发地区钉进快照（不能等到结算再读）");

                // 合法牺牲来源：真实死亡入口（与效果里的 `Sacrifice` 成本同一条 ResolveDeath）
                Assert.IsTrue(g.CardManager.ResolveDeath(card, CardManager.DeathCause.Sacrifice), "来源被牺牲");
                Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "前置：来源已离场");
                Assert.AreEqual(0, TokenCount(g, a0, token, 1), "前置：结算前还没有指示物");

                JzWmFixture.Settle(g);
                Assert.AreEqual(1, TokenCount(g, a0, token, 1),
                    "★来源已不在场，指示物仍必须落在触发时所在的地区（不能因为来源离场就丢失）");
            }

            // ③ 对照：收集**之前**就离场 ⇒ 触发根本不该被收集（不在生效区），自然也不生成
            {
                var g = BtFixture.Game();
                string a0 = JzWmFixture.Area(g, 0);
                var card = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ016_xianhoutaitanniya"), 1, 0);
                g.CardManager.ResolveDeath(card, CardManager.DeathCause.Sacrifice);
                JzWmFixture.Settle(g);           // 先把死亡可能带出的触发清干净
                Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "前置：来源已离场");

                EmitPrepareStep(g);
                Assert.IsNull(EntryOf(g, card), "离场卡不参与准备步骤（不该被收集进堆叠）");
                JzWmFixture.Settle(g);
                Assert.AreEqual(0, TokenCount(g, a0, token, 1), "离场卡不能凭空生成");
            }

            // ④ 对照：入栈后换到**另一个地区** ⇒ 仍用触发时的地区，不是结算时的地区
            {
                var g = BtFixture.Game();
                string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);
                var card = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ016_xianhoutaitanniya"), 1, 0);

                EmitPrepareStep(g);
                g.ZoneManager.MoveToArea(card, a1, 1);
                Assert.AreEqual(a1, card.ZoneDetailId, "前置：来源已换到另一个地区");

                JzWmFixture.Settle(g);
                Assert.AreEqual(1, TokenCount(g, a0, token, 1), "★「本地区」＝触发时所在地区");
                Assert.AreEqual(0, TokenCount(g, a1, token, 1), "不能落到结算时的新地区");
            }

            // ⑤ 同类真卡回归：CQ011 进场触发「在本地区生成一个邪教徒」仍落在**进场地区**
            {
                var g = BtFixture.Game();
                string a1 = JzWmFixture.Area(g, 1);
                // `Field` 已经走真实进场（`ZoneManager` 落区时广播 EnterTrigger），不再额外补一次发点
                JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ011_baoluanshandongzhe"), 1, 1);
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, TokenCount(g, a1, "TK008_xiejiaotu", 1), "同类真卡：进场触发落在进场地区");
                Assert.AreEqual(0, TokenCount(g, JzWmFixture.Area(g, 0), "TK008_xiejiaotu", 1), "不会溢到别的地区");
            }
        }

        /// <summary>走**真实发点**广播准备步骤（`TriggerEmitPoints.OnTurnStarted`），触发收集→排序→入栈全程生产路径。
        /// 注意：**不保证**一定入栈——不在生效区的卡本来就不该收集（对照用例要用到这一点）。</summary>
        private static void EmitPrepareStep(GameInitializer g)
        {
            Assert.IsNotNull(g.TurnManager.EmitPoints, "触发发点必须已装配（GameInitializer 注入）");
            g.TurnManager.EmitPoints.OnTurnStarted();
        }

        // ==================== ②c JZ016·2026-11-28 触发来源地区／生成归属 ====================

        /// <summary>
        /// 固定三块地区的对局（本组用例要分别安放"旁听者 / 事件对象 / 显式目标"）。
        /// 与 `BtFixture.Game` 同款装配，只把初始地区数从 2 改成可配。
        /// </summary>
        private static GameInitializer GameWithAreas(int areaCount)
        {
            var g = new GameInitializer { DebugSeed = 20261112 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areaCount);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            TestGateway.Install(g, new AutoAnswerGateway());
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        /// <summary>挂一条"死亡时在本地区生成一个仙灵斗士"的旁听触发（探针卡，只为制造可比对的两种地区）。</summary>
        private static PlayerCardData ProbeWithEffect(string uid, params EffectData[] effects)
        {
            var t = JzWmFixture.Probe(uid);
            foreach (var e in effects) t.EffectDataList.Add(e);
            return t;
        }

        private static EffectData DeathTokenEffect(string id, string where, bool sameAreaGate = false)
            => new EffectData
            {
                EffectId = id,
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AreaZone,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                EventCardSameAreaAsSelf = sameAreaGate,
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        Args = new Godot.Collections.Array<string> { "TK006_xianlingdoushi", "1", where },
                    },
                },
            };

        private static EffectData DeathTokenEffectAreaTarget(string id)
            => new EffectData
            {
                EffectId = id,
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AreaZone,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                // 显式地区目标（玩家在入堆叠前选定）：机动等"目标地区"类触发同款形态
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        Args = new Godot.Collections.Array<string> { "TK006_xianlingdoushi", "1", "目标地区" },
                    },
                },
            };

        /// <summary>
        /// 【JZ016·2026-11-28】**生成归属＝触发控制者**，不是结算时的实时控制者。
        ///
        /// 断点：`ResolveGenerateToken` 用 `source.ControllerId` 决定 `owner`，而卡一进墓地
        /// `ZoneManager.MoveToGraveyard` 就 `TransferOwnership(card, OwnerId)` 把控制者复位成拥有者
        /// ⇒ B 夺控的泰坦尼亚被牺牲后，指示物生成给**原拥有者 A**（用户报障）。
        ///
        /// 判别力：`TurnManager` 不下发 `entry.StackEffect.ControllerId` ⇒ 本用例末段红（指示物记在 A 名下）；
        /// 引擎不消费该快照（仍读实时 `ControllerId`）⇒ 同样红。
        /// </summary>
        [Scenario("SCN-JZ016-CONTROL-TRANSFER-SPAWN")]
        public void TestJZ016_夺控后的泰坦尼亚被牺牲_原地区为触发控制者生成()
        {
            const string token = "TK006_xianlingdoushi";
            var g = BtFixture.Game();
            string a0 = JzWmFixture.Area(g, 0);
            var card = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ016_xianhoutaitanniya"), 1, 0);

            Assert.AreEqual(1, card.OwnerId, "前置：拥有者＝A");
            // 合法取得控制权：与 `ActionVerb.GainControl` 同一统一出口（不是直接改字段）。
            g.ZoneManager.ChangeController(card, 2);
            Assert.AreEqual(2, card.ControllerId, "前置：B 已夺控");
            Assert.AreEqual(1, card.OwnerId, "前置：拥有者仍是 A");

            EmitPrepareStep(g);
            var entry = EntryOf(g, card);
            Assert.IsNotNull(entry, "准备步骤触发必须经生产入口（收集→排序→入栈）进堆叠");
            Assert.AreEqual(2, entry.StackEffect?.ControllerId,
                "★条目必须记录**触发控制者 B**（不是拥有者 A）");

            // 结算前通过真实死亡入口牺牲：按拥有者归入 A 的墓地，控制者随之复位
            Assert.IsTrue(g.CardManager.ResolveDeath(card, CardManager.DeathCause.Sacrifice), "合法牺牲");
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "前置：来源已离场");
            Assert.AreEqual(1, card.ControllerId,
                "前置：进墓地后控制者被复位成拥有者（这正是旧实现取错归属的根因）");

            JzWmFixture.Settle(g);
            Assert.AreEqual(1, TokenCount(g, a0, token, 2),
                "★指示物必须落在触发地区、由**触发控制者 B** 控制");
            Assert.AreEqual(0, TokenCount(g, a0, token, 1), "★不能生成给原拥有者 A");
        }

        /// <summary>
        /// 【JZ016·2026-11-28】**来源地区 ≠ 事件地区**：三块地区分别放旁听来源、事件对象、显式目标。
        ///
        /// 断点：`TriggerRegistry` 无条件优先把 `ctx.SourceAreaAtTrigger`（**事件**地区）写进栈条目 ⇒
        /// 旁听者与事件主体不在同一区时，「本地区」错读事件地（生成到别人的地区）。
        ///
        /// 三段断言：
        ///  ① 依来源地的动作落在**来源地**（旁听者在 a0、事件在 a1 ⇒ 指示物落 a0）；
        ///  ② 事件条件仍按**事件地**判断（`EventCardSameAreaAsSelf` 在 a1 事件下不收集，在 a0 事件下收集）；
        ///  ③ 玩家显式选定的地区按**选定地**结算（目标地区＝a2，而不是来源 a0/事件 a1）。
        /// 另验来源在入栈后**移动**到 a2，结算仍落 a0（快照不被实时位置改写）。
        /// </summary>
        [Scenario("SCN-TRIGGER-AREA-SEPARATION")]
        public void TestTriggerArea_旁观来源地事件地和显式目标地独立()
        {
            const string token = "TK006_xianlingdoushi";

            // ---------- ① 来源地：旁听者在 a0，事件（死亡）发生在 a1 ----------
            {
                var g = GameWithAreas(3);
                var a0 = JzWmFixture.Area(g, 0);
                var a1 = JzWmFixture.Area(g, 1);
                var a2 = JzWmFixture.Area(g, 2);
                var listener = JzWmFixture.Field(g,
                    ProbeWithEffect("probe_local_listener", DeathTokenEffect("P_LOCAL", "本地区")), 1, 0);
                var victim = JzWmFixture.Field(g, JzWmFixture.Probe("probe_victim_a1"), 2, 1);

                g.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);
                var entry = EntryOf(g, listener);
                Assert.IsNotNull(entry, "旁听者的死亡触发应被收集入栈");
                Assert.AreEqual(a0, entry.StackEffect?.SourceAreaAtTrigger,
                    "★旁听者的来源地区＝**自己所在的 a0**（不能读事件地 a1）");
                Assert.AreEqual(a1, entry.TargetAreaId,
                    "事件地区仍原样保留在条目里供**触发谓词**使用（WinnerInSameArea 等），与来源快照是两个事实");

                // 来源在入栈后移动到第三个地区：结算仍必须用快照（不是实时位置）
                g.ZoneManager.MoveToArea(listener, a2, 1);
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, TokenCount(g, a0, token, 1), "★「本地区」＝触发那一刻的 a0");
                Assert.AreEqual(0, TokenCount(g, a1, token, 1), "不能落到事件地区 a1");
                Assert.AreEqual(0, TokenCount(g, a2, token, 1), "也不能跟着来源的实时移动落到 a2");
            }

            // ---------- ② 事件条件：同一张旁听卡，事件在 a1 不触发、在 a0 触发 ----------
            {
                var g = GameWithAreas(3);
                var a0 = JzWmFixture.Area(g, 0);
                var listener = JzWmFixture.Field(g,
                    ProbeWithEffect("probe_same_area_gate", DeathTokenEffect("P_SAME", "本地区", sameAreaGate: true)), 1, 0);

                var farVictim = JzWmFixture.Field(g, JzWmFixture.Probe("probe_victim_far"), 2, 1);
                g.CardManager.ResolveDeath(farVictim, CardManager.DeathCause.Destroy);
                Assert.IsNull(EntryOf(g, listener),
                    "★事件卡在 a1、旁听者在 a0 ⇒ 「同一地区」条件按**事件地**判为不成立，不收集");
                JzWmFixture.Settle(g);
                Assert.AreEqual(0, TokenCount(g, a0, token, 1), "条件不成立时什么也不生成");

                var nearVictim = JzWmFixture.Field(g, JzWmFixture.Probe("probe_victim_near"), 2, 0);
                g.CardManager.ResolveDeath(nearVictim, CardManager.DeathCause.Destroy);
                Assert.IsNotNull(EntryOf(g, listener), "事件卡同在本地区 ⇒ 条件成立、照常收集");
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, TokenCount(g, a0, token, 1), "同地区事件下正常生成");
            }

            // ---------- ③ 显式目标地区：玩家选 a2 ⇒ 落 a2，而不是来源 a0 / 事件 a1 ----------
            {
                var g = GameWithAreas(3);
                var a0 = JzWmFixture.Area(g, 0);
                var a1 = JzWmFixture.Area(g, 1);
                var a2 = JzWmFixture.Area(g, 2);
                var listener = JzWmFixture.Field(g,
                    ProbeWithEffect("probe_area_target", DeathTokenEffectAreaTarget("P_AREA")), 1, 0);
                var gw = (AutoAnswerGateway)TestGateway.InstallAny(g, new AutoAnswerGateway { PreferUid = a2 });
                var victim = JzWmFixture.Field(g, JzWmFixture.Probe("probe_victim_area"), 2, 1);

                g.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);
                var entry = EntryOf(g, listener);
                Assert.IsNotNull(entry, "地区目标触发应入栈");
                Assert.IsTrue(entry.StackEffect?.IsAreaTarget == true, "前置：本条声明地区目标");
                Assert.AreEqual(a2, entry.TargetAreaId, "★显式选定的地区＝a2（玩家的选择优先）");
                Assert.AreEqual(a0, entry.StackEffect?.SourceAreaAtTrigger,
                    "来源快照仍如实记录 a0（与目标地区是两个事实）");
                Assert.IsTrue(gw.Requests.Exists(r => r != null && r.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTarget),
                    "地区目标经真实选目标通道取候选");

                JzWmFixture.Settle(g);
                Assert.AreEqual(1, TokenCount(g, a2, token, 1), "★「目标地区」结算到玩家选定的 a2");
                Assert.AreEqual(0, TokenCount(g, a0, token, 1), "不因来源在 a0 就落 a0");
                Assert.AreEqual(0, TokenCount(g, a1, token, 1), "也不落事件地 a1");
            }
        }

        /// <summary>
        /// 【JZ016·2026-11-28】**"来源失效"与"地区失效"是两件事，分开判断**。
        ///
        ///  · 来源在**收集前**离场 ⇒ 不满足生效区 ⇒ 根本没有触发；
        ///  · 来源在**入栈后**离场、快照地区仍有效 ⇒ 照常生成（供给动作本身的合法性）；
        ///  · 快照地区**自身已失效** ⇒ 动作按合法性收尾（`GenerateToken` 未生效），
        ///    绝不把指示物塞进不存在的地区。
        ///
        /// 判别力：去掉 `ResolveGenerateToken` 的注册地区校验 ⇒ 第三段会把指示物生成到幽灵地区（红）。
        /// </summary>
        [Scenario("SCN-JZ016-SOURCE-VS-AREA-FAILURE")]
        public void TestJZ016_来源和地区的两种失效分开判断()
        {
            const string token = "TK006_xianlingdoushi";
            const string eid = "JZ016_3_PrepareCreateFairyWarrior";

            // ① 收集前离场 ⇒ 无触发
            {
                var g = BtFixture.Game();
                string a0 = JzWmFixture.Area(g, 0);
                var card = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ016_xianhoutaitanniya"), 1, 0);
                g.CardManager.ResolveDeath(card, CardManager.DeathCause.Sacrifice);
                JzWmFixture.Settle(g);
                EmitPrepareStep(g);
                Assert.IsNull(EntryOf(g, card), "离场卡不在生效区 ⇒ 准备步骤不收集它");
                JzWmFixture.Settle(g);
                Assert.AreEqual(0, TokenCount(g, a0, token, 1), "来源失效 ⇒ 不生成");
            }

            // ② 入栈后离场、地区有效 ⇒ 照常生成（动作本身合法）
            {
                var g = BtFixture.Game();
                string a0 = JzWmFixture.Area(g, 0);
                var card = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ016_xianhoutaitanniya"), 1, 0);
                EmitPrepareStep(g);
                Assert.IsNotNull(EntryOf(g, card), "前置：已入栈");
                g.CardManager.ResolveDeath(card, CardManager.DeathCause.Sacrifice);
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, TokenCount(g, a0, token, 1), "★来源失效但地区有效 ⇒ 照常生成");
            }

            // ③ 快照地区自身失效 ⇒ fail-closed（不生成、不抛异常、动作记账可读）
            {
                var g = BtFixture.Game();
                string a0 = JzWmFixture.Area(g, 0);
                var card = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ016_xianhoutaitanniya"), 1, 0);
                var eff = card.PlayerTemplate.EffectDataList.First(e => e.EffectId == eid);

                const string ghostArea = "area_ghost_never_registered";
                EffectEngine.Instance.ResolveEffect(eff, card, null, ghostArea, -1, -1, -1, null, -1, -1,
                    sourceAreaAtTrigger: ghostArea);
                Assert.AreEqual(0, TokenCount(g, a0, token, 1), "不能落回来源当前地区");
                Assert.AreEqual(0, TokenCount(g, ghostArea, token, 1), "不能生成到已失效的地区");
                Assert.IsNotNull(EffectEngine.Instance.LastActionOutcome, "动作必须有可读的收尾记账");
                Assert.IsTrue((EffectEngine.Instance.LastActionOutcome.Reason ?? "").Contains("落点地区已失效"),
                    $"★地区失效必须按动作合法性收尾（实际：{EffectEngine.Instance.LastActionOutcome.Reason}）");
            }
        }

        /// <summary>堆叠里属于该卡的条目（没有 ⇒ null）。</summary>
        private static StackEntry EntryOf(GameInitializer g, CardInstance card)
            => g.StackManager.Entries.FirstOrDefault(e => e.SourceCardUid == card.UID);

        // ==================== ③ JZ041_2 宿主受伤额外 1 创伤 ====================

        /// <summary>
        /// 判别力：去掉 `EventCardIsAttachHost` ⇒ 任何角色受伤都触发（多触发）；
        /// 把 `Args` 里的「创伤」去掉 ⇒ 变普通伤害（创伤与伤害互斥，`OnDamaged` 不再触发）。
        /// </summary>
        [Scenario("SCN-JZ041-HOST-EXTRA-TRAUMA")]
        public void TestJZ041_宿主受伤额外造成创伤()
        {
            var g = BtFixture.Game();
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("p_j41_host"), 1, 0);
            var other = JzWmFixture.Field(g, JzWmFixture.Probe("p_j41_other"), 1, 0);
            var att = g.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ041_shuaibaizhihuan"), 1);
            g.ZoneManager.AttachAndRegister(att, host);
            Assert.IsTrue(ReferenceEquals(host, att.AttachedTo), "前置：双向引用已建立");

            const string eid = "JZ041_2_ExtraTraumaOnHostDamaged";
            var e = Find(att.PlayerTemplate, eid);
            Assert.AreEqual(EffectTiming.OnDamaged, e.Timing, "时机＝受到伤害");
            Assert.IsTrue(Find(att.PlayerTemplate, eid).TargetIsEventCard, "作用对象＝受损的宿主本身");

            // 正例：宿主受伤 ⇒ 收集到 ⇒ 额外 1 点创伤
            var got = Collect(g, GameEvent.OnDamaged, new TriggerContext
            {
                SourceCard = host, ContextCard = host, TriggeringPlayerId = 1,
            }, att);
            var entry = got.FirstOrDefault(x => x.EffectDataRef?.EffectId == eid);
            Assert.IsNotNull(entry, "★宿主受伤必须收集到这条触发");
            int before = host.Trauma;
            EffectEngine.Instance.ResolveEffect(e, att, host, null);
            Assert.AreEqual(before + 1, host.Trauma, "★必须真的额外造成 1 点创伤（创伤记在 Trauma，不是 Damage）");

            // 负例：别的角色受伤 ⇒ 不收集（EventCardIsAttachHost）
            var denied = Collect(g, GameEvent.OnDamaged, new TriggerContext
            {
                SourceCard = other, ContextCard = other, TriggeringPlayerId = 1,
            }, att);
            Assert.IsFalse(denied.Any(x => x.EffectDataRef?.EffectId == eid),
                "★不是「受此结附的角色」受伤 ⇒ 不触发");
        }

        // ==================== ④ JZ074 快速行动：遏制1 后抓一张 ====================

        /// <summary>
        /// 判别力：把 `PlayTiming` 从 `Response` 改成普通 ⇒ 无优先权时打不出；
        /// 把 `Curb` 的 `Args[1]` 从「对手」改成「本方」⇒ 自己掉标志 → 红。
        /// </summary>
        [Scenario("SCN-JZ074-CURB-THEN-DRAW")]
        public void TestJZ074_快速行动遏制对手后抓牌()
        {
            var g = BtFixture.Game();
            var tmpl = JzWmFixture.Load("JZ", "JZ074_yiwaishigu");
            var e = Find(tmpl, "JZ074_1_Curb1ThenDraw");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "快速行动打出的时机");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "「快速行动」＝响应时机可打出");
            Assert.AreEqual(ActionVerb.Curb, e.Actions[0].Verb, "第一个动作＝遏制");
            Assert.AreEqual("1", e.Actions[0].Args[0], "遏制 1");
            Assert.AreEqual("对手", e.Actions[0].Args[1], "遏制的对象是对手");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[1].Verb, "第二个动作＝抓牌");

            // 行为：真实打出 → 手牌净 +1（抓 1，打出的那张离手）
            var inHand = BtFixture.Hand(g, "JZ074_yiwaishigu", 1);
            g.PlayerManager.GrantTemporaryMana(1, 5);
            int handBefore = g.TurnManager.GetHandOf(1).Count;
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, inHand.UID, null, null), "快速行动应能打出");
            JzWmFixture.Settle(g);
            Assert.AreEqual(handBefore, g.TurnManager.GetHandOf(1).Count,
                "★打出（-1）＋抓牌（+1）⇒ 手牌数不变（抓牌真的发生）");
        }

        // ==================== ⑤ XG001 打出法术抓一张（本方限定） ====================

        /// <summary>
        /// 判别力（本批修的缺口）：去掉 `EventCardRelation="本方"` ⇒ **对手**打出法术也抓 → 负例红。
        /// 修复前实测确实红过。
        /// </summary>
        [Scenario("SCN-XG001-DRAW-ON-OWN-SORCERY")]
        public void TestXG001_只在本方打出法术时抓牌()
        {
            var g = BtFixture.Game();
            var src = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG001_yinyaotanqiuzhe"), 1, 0);
            const string eid = "XG001_1_DrawOnSorcery";

            var sorcery = new PlayerCardData { UID = "p_sxg1", CardName = "p_sxg1", Defense = 20,
                CategoryFlag = CardCategory.Sorcery, _effectsInjected = true };
            sorcery.SubCategories.Add("法术");

            // 正例：本方打出
            var mine = g.CardManager.CreateCardInstance(sorcery, 1);
            var got = Collect(g, GameEvent.OnCardPlayed, new TriggerContext
            {
                SourceCard = mine, ContextCard = mine, TriggeringPlayerId = 1,
            }, src);
            Assert.IsTrue(got.Any(x => x.EffectDataRef?.EffectId == eid),
                "★本方打出法术必须收集到「抓一张」");

            // 负例：对手打出（卡文是「当你打出」）
            var theirs = g.CardManager.CreateCardInstance(sorcery, 2);
            var denied = Collect(g, GameEvent.OnCardPlayed, new TriggerContext
            {
                SourceCard = theirs, ContextCard = theirs, TriggeringPlayerId = 2,
            }, src);
            Assert.IsFalse(denied.Any(x => x.EffectDataRef?.EffectId == eid),
                "★对手打出法术**不**触发（本批补 `EventCardRelation=\"本方\"` 前这里是红的）");

            // 行为：结算后真的抓一张
            int deckBefore = g.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count;
            int handBefore = g.TurnManager.GetHandOf(1).Count;
            EffectEngine.Instance.ResolveEffect(Find(src.PlayerTemplate, eid), src, null, null);
            Assert.AreEqual(deckBefore - 1, g.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count,
                "★牌库必须真的少一张（抓牌落地）");
            Assert.AreEqual(handBefore + 1, g.TurnManager.GetHandOf(1).Count, "手牌 +1");
        }

        // ==================== ⑥ XG031_5 横置对图标角色造成 1 点创伤 ====================

        /// <summary>判别力：把 `Args` 的「创伤」去掉 ⇒ 变普通伤害（创伤才结算为创伤）。</summary>
        [Scenario("SCN-XG031-TRAUMA-ICON-TARGET")]
        public void TestXG031_对图标角色造成创伤()
        {
            var g = BtFixture.Game();
            var tmpl = JzWmFixture.Load("XG", "XG031_mizhicuimilakuiya");
            var e = Find(tmpl, "XG031_5_TraumaIconCharacter");

            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "角色行动能力");
            Assert.AreEqual("行动", e.ActivateWindow, "行动窗口");
            Assert.AreEqual("横置本角色", e.ActivateCondition, "横置自身是代价");
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[0].Verb, "动作＝造成伤害");
            Assert.IsTrue(e.Actions[0].Args.Contains("创伤"), "落点是**创伤**（不是普通伤害）");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标＝角色");
            Assert.IsTrue(e.Target.NeedsSelection, "需要选目标");

            // 行为：结算在带图标的敌方角色上 → 创伤真的落
            var src = JzWmFixture.Field(g, tmpl, 1, 0);
            var victim = JzWmFixture.Field(g, JzWmFixture.Probe("p_xg31_victim"), 2, 0);
            victim.Grant("Icon", "黑眼", 1);
            int before = victim.Trauma;
            EffectEngine.Instance.ResolveEffect(e, src, victim, null);
            Assert.AreEqual(before + 1, victim.Trauma, "★目标必须真的受到 1 点创伤（记在 Trauma）");
        }

        // ==================== ⑦ TK002 结附地区额外获得黄昏/异界类别 ====================

        /// <summary>
        /// 判别力：把 `GrantToHost` 去掉 ⇒ 类别授予落在附属自身（地区拿不到）→ 红；
        /// 把 `Scope` 写成 `AreaZone` ⇒ 附属区里不生效 → 红（地区附属必须 `AttachTarget`）。
        /// </summary>
        [Scenario("SCN-TK002-AREA-SUBCATEGORY")]
        public void TestTK002_地区获得黄昏与异界类别()
        {
            var g = BtFixture.Game();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = JzWmFixture.Load("TK", "TK002_huanghunjieyu");
            var e = Find(tmpl, "TK002_1_GrantAreaSubCategories");
            Assert.AreEqual(ZoneScope.AttachTarget, e.Scope, "结附于地区的附属 ⇒ 生效区 AttachTarget");
            Assert.IsTrue(e.GrantToHost, "授予落点＝宿主（这里是**地区实例**）");

            var area = g.AreaManager.GetAreaInstance(a0);
            Assert.IsNotNull(area, "前置：地区实例存在");
            bool hadDusk = area.HasSubCategory("黄昏"), hadOther = area.HasSubCategory("异界");

            var att = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(att, null, a0);
            g.EffectEngine.RegisterPersistent(att);

            Assert.IsTrue(area.HasSubCategory("黄昏") || hadDusk, "★受此结附的地区获得「黄昏」类别");
            Assert.IsTrue(area.HasSubCategory("异界") || hadOther, "★受此结附的地区获得「异界」类别");
            Assert.IsFalse(att.HasSubCategory("黄昏") && !area.HasSubCategory("黄昏"), "★授予落在**地区**上（附属自身不是授予对象）");

            // 撤销：附属离场 ⇒ 地区失去这两个类别（若原本没有）
            g.ZoneManager.MoveToGraveyard(att, 1);
            if (!hadDusk) Assert.IsFalse(area.HasSubCategory("黄昏"), "★附属离场后授予被精确撤销");
            if (!hadOther) Assert.IsFalse(area.HasSubCategory("异界"), "★异界同样撤销");
        }

        // ==================== ⑧ XG039_2 每回合首张 ≥6 费牌减 2 ====================

        /// <summary>
        /// 判别力：把 `PerTurn` 去掉 ⇒ 整回合无限次减费（每张都减）→ 红；
        /// 把 `Filter` 从 `费用:>=6` 改成不设 ⇒ 小费牌也减 → 红。
        /// 本用例钉**声明口径**；减费的实际扣减由 NP61 的 `ContinuousCostMod` 单测覆盖。
        /// </summary>
        [Scenario("SCN-XG039-FIRST-BIG-DISCOUNT")]
        public void TestXG039_每回合首张六费牌减费口径()
        {
            var tmpl = JzWmFixture.Load("XG", "XG039_zhuchanggeshou");
            var e = Find(tmpl, "XG039_2_DiscountFirstBigCardPerTurn");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续规则");
            Assert.AreEqual(ZoneScope.AreaZone, e.Scope, "在场期生效");
            Assert.IsNotNull(e.ContinuousCostMod, "必须走费用修正通道（不是自造字段）");
            Assert.AreEqual(2, e.ContinuousCostMod.Amount, "减 2");
            Assert.AreEqual("费用:>=6", e.ContinuousCostMod.Filter, "只对印刷费用 ≥6 的牌生效");
            Assert.AreEqual("打出,现身", e.ContinuousCostMod.CostScope, "打出与付费翻面共用同一份计数");
            Assert.IsTrue(e.ContinuousCostMod.PerTurn, "★每回合可再生的一次性（去掉就会整回合无限减）");
        }

        // ==================== ⑨ XG048_5 展示的罪犯角色牌 +X（按印刷图标数） ====================

        /// <summary>
        /// 判别力：把 `Filter` 的「类别:角色」去掉 ⇒ 罪犯事务牌也被加成；
        /// 把 `Expr` 末段「印刷」去掉 ⇒ 把运行期授予的图标也算进去（多算）→ 红。
        /// 本用例钉**声明口径**；展示加成的实际数值由 `SecretDuelTests` 的同原语单测覆盖。
        /// </summary>
        [Scenario("SCN-XG048-SHOWN-OUTLAW-BONUS")]
        public void TestXG048_展示罪犯角色按印刷图标加成()
        {
            var tmpl = JzWmFixture.Load("XG", "XG048_tielongquanjisaichang");
            var e = Find(tmpl, "XG048_5_ShownOutlawBonus");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续规则");
            Assert.AreEqual("子类别:罪犯;类别:角色", e.SecretDuelShownBonusFilter,
                "★筛选两段都要：罪犯 ＋ 角色（只写罪犯会把罪犯事务牌也算进来）");
            Assert.IsTrue(e.SecretDuelShownBonusExpr.Contains("黑刀,白刀"), "X＝黑刀与白刀图标数之和");
            Assert.IsTrue(e.SecretDuelShownBonusExpr.Contains("印刷"),
                "★只数**印刷**图标（运行期授予的黑刀/白刀不计入）");
            Assert.IsTrue(e.SecretDuelShownBonusExpr.Contains("目标"),
                "求值对象＝本次被展示的那张牌（不是本卡自己）");
        }

        // ==================== ⑩ JZ037 消灭所有角色、暗藏者和附属，再毁灭所有地区 ====================

        /// <summary>
        /// R187 下暗藏者有独立身份。终焉明示消灭暗藏者，两个区域的暗藏者都应入墓。
        /// 毁灭地区与消灭卡牌是并列动作。
        /// </summary>
        [Scenario("SCN-JZ037-DESTROY-ALL-THEN-AREAS")]
        public void TestJZ037_消灭所有角色与附属再毁灭所有地区()
        {
            var g = BtFixture.Game();
            string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);
            var tmpl = JzWmFixture.Load("JZ", "JZ037_zhongyan");
            var e = Find(tmpl, "JZ037_1_DestroyAllThenAllAreas");

            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务牌结算时发动");
            Assert.AreEqual(ActionVerb.DestroyAll, e.Actions[0].Verb, "① 消灭所有角色、暗藏者和附属");
            Assert.AreEqual("角色、暗藏者和附属", e.Actions[0].Args[0], "终焉明确包含暗藏者");
            Assert.AreEqual(ActionVerb.DestroyArea, e.Actions[1].Verb, "② 毁灭所有地区");
            Assert.AreEqual("所有", e.Actions[1].Args[0], "★不限地区（不是本地区）");
            Assert.IsFalse(e.Actions[1].ThenDependent, "★两段并列（不是「然后」，前段无对象也照样毁灭地区）");

            var c1 = JzWmFixture.Field(g, JzWmFixture.Probe("p_j37_a"), 1, 0);
            var c2 = JzWmFixture.Field(g, JzWmFixture.Probe("p_j37_b"), 2, 1);
            var covert = JzWmFixture.Field(g, JzWmFixture.Probe("p_j37_covert"), 1, 1);
            covert.SetCovert(true);
            var attachedCovert = g.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ072_daoheshenshetongzi"), 2);
            g.ZoneManager.AttachAndRegister(attachedCovert, null, a1);
            attachedCovert.SetCovert(true);
            Assert.IsTrue(covert.IsCovert && attachedCovert.IsCovert);
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, attachedCovert.CurrentZone);
            var att = g.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ004_chuansongmen"), 1);
            g.ZoneManager.AttachAndRegister(att, null, a0);

            EffectEngine.Instance.ResolveEffect(e, g.CardManager.CreateCardInstance(tmpl, 1), null, null);

            Assert.AreNotEqual(CardZone.AreaZone, c1.CurrentZone, "★第一个角色被消灭");
            Assert.AreNotEqual(CardZone.AreaZone, c2.CurrentZone, "★敌方角色同样被消灭（不限敌我）");
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone, "争夺区暗藏者被消灭");
            Assert.AreEqual(CardZone.Graveyard, attachedCovert.CurrentZone, "潜伏后仍在附属区的暗藏者也被消灭");
            Assert.AreNotEqual(CardZone.AttachedZone, att.CurrentZone, "★附属也被消灭");
            Assert.IsTrue(g.AreaManager.IsAreaDestroyed(a0), "★本地区获得毁灭标志");
            Assert.IsTrue(g.AreaManager.IsAreaDestroyed(a1), "★所有地区都毁灭（不是只毁灭本地区）");
        }

        // ==================== ⑪ XG013 牺牲另一个邪教徒换下一张减费 ====================

        /// <summary>
        /// 判别力：把 `SacrificeCost.ExcludeSource` 去掉 ⇒ 可以牺牲来源自己（卡文是「另一个」）→ 红；
        /// 把 `Args[2]` 的 `组织:鸣钟教派|域:血` 改成不设 ⇒ 任何牌都减 → 红。
        /// </summary>
        [Scenario("SCN-XG013-SACRIFICE-DISCOUNT")]
        public void TestXG013_牺牲另一个邪教徒换减费()
        {
            var g = BtFixture.Game();
            var tmpl = JzWmFixture.Load("XG", "XG013_malilindeboge");
            var e = Find(tmpl, "XG013_2_CostReduceForBellOrBlood");

            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "角色行动能力");
            Assert.AreEqual("快速行动", e.ActivateWindow, "快速行动窗口可发动");
            Assert.IsNotNull(e.SacrificeCost, "牺牲是**代价**（不是效果步骤）");
            Assert.AreEqual("邪教徒", e.SacrificeCost.SubCategories[0], "只能牺牲邪教徒");
            Assert.IsTrue(e.SacrificeCost.ExcludeSource, "★卡文写「另一个」⇒ 不得牺牲来源自身");
            Assert.AreEqual(ActionVerb.Gain, e.Actions[0].Verb, "效果＝获得减费");
            Assert.AreEqual("2", e.Actions[0].Args[1], "减 2");
            Assert.IsTrue(e.Actions[0].Args[2].Contains("组织:鸣钟教派"), "限定鸣钟教派牌");
            Assert.IsTrue(e.Actions[0].Args[2].Contains("域:血"), "或具有【血】图标的牌（任中其一）");
            Assert.AreEqual("一次性", e.Actions[0].Args[3], "★只作用于**下一张**（不是整回合无限）");

            // 行为：场上没有另一个邪教徒 ⇒ 代价付不出，发动被拒
            var src = JzWmFixture.Field(g, tmpl, 1, 0);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(src, e, null),
                "★没有另一个邪教徒时发动必须被拒（代价门禁真的在把关）");
        }
    }
}
