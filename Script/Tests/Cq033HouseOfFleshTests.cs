using System.Collections.Generic;
using System.Reflection;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【NP73/NP74·2026-11-21】CQ033 血肉之屋整卡验收。
    ///
    /// <para>卡文两段：</para>
    /// <list type="bullet">
    /// <item>准备步骤强制触发：每位玩家各选择一个其所操控的**角色或附属**并将其封印在血肉之屋上（不能选自身）；</item>
    /// <item>结束步骤强制触发：隐秘等级高于敌方玩家 且 其上 ≥7 张封印 ⇒ 你**赢得本地区**。</item>
    /// </list>
    ///
    /// <para>本套件守六件事（每条都对应一个**可观测**的错误，不是结构复述）：</para>
    /// <list type="number">
    /// <item>结构：两条效果各自的 Timing / Forced / Args / 门禁串；</item>
    /// <item>**排除自身**：P1 场上"血肉之屋 + 一个角色"，兜底候选必须先撞到自身——漏掉排除时
    ///       `SealCard(自身,自身)` 静默 false，该玩家的角色**不会被封**（不是"多封了一张"）；</item>
    /// <item>**含附属**：P1 只操控一个附属（结附在对手角色上）时仍能被封——漏掉并集则 P1 无候选直接跳过；</item>
    /// <item>**赢取完整流程**：7 张 ＋ 隐秘占优 ⇒ 旧地区 uid 注销、地区卡进 P1 计分区、CQ033 按区内卡归位回牌库底；</item>
    /// <item>**6 张不赢**（阈值是 ≥7，不是 ≥6）；</item>
    /// <item>**隐秘不占优不赢**（同等或落后都不满足，判据是严格高于）。</item>
    /// </list>
    ///
    /// <para>⚠ 第 4 条的"结算期排队"由本用例的**驱动方式**证明：结束步骤的触发正在结算时堆叠非空，
    /// `ActionVerb.Win` 只能登记；若有人把它改回"直接调 `TryStartAreaWin`"，地区会**完全不动**
    /// 且不留任何错误日志（那条路径第一行就 return）。</para>
    /// </summary>
    public class Cq033HouseOfFleshTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string HouseUid = "CQ033_xuerouzhiwu";

        // ==================== rig ====================

        private static GameInitializer NewGame()
        {
            var g = new GameInitializer { DebugSeed = 20261121 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(3);   // 赢取后要翻新地区 ⇒ 多备一个槽
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var t = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            Assert.IsNotNull(t, "找不到卡数据 " + name);
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = cat,
                // ⚠ 给 3 而不是 0：`Defense == 0` 会被"0 防御即消灭"的状态检查当场送进墓地
                // （附属探针也一样），布置阶段就死掉的卡测不出候选收集。
                Defense = 3,
                Colors = new Array<CardColor>(),
                SubCategories = new Array<string>(),
                MagicDomains = new Array<MagicDomain>(),
                _effectsInjected = true,
            };
            return t;
        }

        private static string Area(GameInitializer g, int n = 0) => g.AreaManager.GetOrderedAreaUids()[n];

        private static CardInstance Field(GameInitializer g, PlayerCardData t, int pid, int areaIndex = 0)
        {
            var c = g.CardManager.CreateCardInstance(t, pid);
            g.ZoneManager.MoveToArea(c, Area(g, areaIndex), pid);
            return c;
        }

        /// <summary>
        /// 把附属真正**结附**到宿主上。
        /// ⚠ 顺序不能反：`MoveToAttachedZone` 内部会经 `RemoveFromAllZones` 走到
        /// `ResetToBaseState()`（清 `IsAttached`/`IsSeal`），所以"先设关系再移动"会被清掉；
        /// 必须**先移动、后建立关系**。
        /// </summary>
        private static CardInstance AttachTo(GameInitializer g, CardInstance att, CardInstance host, int owner)
        {
            g.ZoneManager.MoveToAttachedZone(att, host.ZoneDetailId ?? Area(g), owner);
            att.IsAttached = true;
            att.AttachedTo = host;
            if (host.AttachedCards == null) host.AttachedCards = new List<CardInstance>();
            host.AttachedCards.Add(att);
            return att;
        }

        /// <summary>把一张探针封印到宿主上（走唯一出口，不手搓引用）。</summary>
        private static CardInstance SealProbe(GameInitializer g, CardInstance host, string uid)
        {
            var c = g.CardManager.CreateCardInstance(Probe(uid), 1);
            g.ZoneManager.MoveToArea(c, host.ZoneDetailId, 1);
            Assert.IsTrue(g.TurnManager.SealCard(c, host), "前置：探针应能封印到宿主上");
            return c;
        }

        private static void Invoke(GameInitializer g, string method)
        {
            var mi = typeof(TurnManager).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(mi, $"TurnManager.{method} 不存在（改名了就更新本用例）");
            mi.Invoke(g.TurnManager, null);
        }

        private static void Settle(GameInitializer g)
        {
            for (int i = 0; i < 40 && !g.StackManager.IsEmpty; i++) Invoke(g, "ResolveStackTop");
            Assert.IsTrue(g.StackManager.IsEmpty, "堆叠应清空");
        }

        private static bool SealedOn(CardInstance card, CardInstance host)
            => card != null && ReferenceEquals(card.SealedBy, host) && card.CurrentZone == CardZone.SealedZone;

        // ==================== ① 结构 ====================

        /// <summary>两条效果的动作/时机/门禁必须是卡文原样；参数写错（尤其 Args[5]）会让整条静默失效。</summary>
        [Scenario("SCN-CQ033-STRUCT")]
        public void TestCQ033结构_两条效果的动作与门禁()
        {
            var tmpl = LoadCq(HouseUid);

            var e1 = Find(tmpl, "CQ033_1_SealEachPlayerPick");
            Assert.IsNotNull(e1, "① 准备步骤封印效果存在");
            Assert.AreEqual(EffectTiming.OnTurnStarted, e1.Timing, "① 时机＝准备步骤");
            Assert.IsTrue(e1.Forced, "① 卡文「强制触发」⇒ Forced");
            Assert.AreEqual(1, e1.Actions.Count, "① 只有一条动作");
            Assert.AreEqual(ActionVerb.EachPlayerPick, e1.Actions[0].Verb, "① 走 EachPlayerPick");
            Assert.AreEqual("争夺区", e1.Actions[0].Args[0], "① 来源区＝争夺区");
            Assert.AreEqual("封印", e1.Actions[0].Args[3], "① 处置＝封印（NP73 新增的第 6 种）");
            Assert.AreEqual("含附属;排除自身", e1.Actions[0].Args[5],
                "① 候选修饰：含附属（并集）＋排除自身；漏任一项都会静默失效");

            var e2 = Find(tmpl, "CQ033_2_WinAreaIfSecretAndSevenSealed");
            Assert.IsNotNull(e2, "② 结束步骤赢取效果存在");
            Assert.AreEqual(EffectTiming.OnTurnEnded, e2.Timing, "② 时机＝结束步骤");
            Assert.IsTrue(e2.Forced, "② 卡文「强制触发」⇒ Forced");
            Assert.AreEqual(1, e2.Actions.Count, "② 只有一条动作");
            Assert.AreEqual(ActionVerb.Win, e2.Actions[0].Verb, "② 走 Win（赢得本地区，不是判局胜利）");
            Assert.AreEqual("隐秘等级高于敌方玩家&封印数至少|7", e2.Condition?.Predicate,
                "② 门禁＝严格高于 ＋ ≥7（两半都是既有谓词，`&` 是既有多谓词 AND）");
        }

        // ==================== ② 排除自身 ====================

        /// <summary>
        /// P1 场上只有「血肉之屋」＋一个普通角色。兜底候选按 `_area` 顺序先撞到血肉之屋自己，
        /// 若漏掉 `排除自身`：`SealCard(自身, 自身)` 返回 false ⇒ **该玩家的角色不会被封**（静默白选一次）。
        /// </summary>
        [Scenario("SCN-CQ033-EACH-SEAL")]      // 每人各一张（P1/P2 各被封一张）
        [Scenario("SCN-CQ033-EXCLUDE-SELF")]   // 且 P1 兜底候选先撞自身，仍封到自己的角色
        public void TestCQ033排除自身_本卡的操控者不会封到本卡上()
        {
            var g = NewGame();
            // 顺序很重要：先放血肉之屋 ⇒ `_area` 里它排在 P1 候选的第一位（兜底会先撞它）
            var house = Field(g, LoadCq(HouseUid), 1);
            var p1Char = Field(g, Probe("p1_grunt"), 1);
            var p2Char = Field(g, Probe("p2_grunt"), 2);

            Invoke(g, "DoPrepare");
            Settle(g);

            Assert.IsTrue(SealedOn(p1Char, house), "★P1 的角色被封（漏掉排除自身时，这里会封成『血肉之屋自己』并静默失败）");
            Assert.IsTrue(SealedOn(p2Char, house), "★P2 的角色被封（每位玩家各一个）");
            Assert.IsFalse(house.IsSeal, "血肉之屋自身不是封印卡");
            Assert.AreEqual(2, house.SealedCards?.Count ?? 0, "其上恰好 2 张（每人一张，不含自身）");
        }

        // ==================== ③ 含附属 ====================

        /// <summary>
        /// P1 只操控一个**附属**（结附在对手角色上）。漏掉 `含附属` ⇒ 附属不单独成桶 ⇒ P1 无候选跳过；
        /// 而原实现的 `if (c.IsAttached) continue;` 正是为"回手/入手"语义防的，对"封印"必须放开。
        /// </summary>
        [Scenario("SCN-CQ033-ATTACHED")]
        [Scenario("SCN-CQ033-EXCLUDES-COVERT-CHARACTERS")]
        public void TestCQ033含附属_只操控附属时仍能被封印且结附已解除()
        {
            var g = NewGame();
            var house = Field(g, LoadCq(HouseUid), 1);
            var covert = Field(g, Probe("p1_covert"), 1);
            covert.SetCovert(true);
            var enemyHost = Field(g, Probe("p2_host"), 2);
            var att = g.CardManager.CreateCardInstance(Probe("p1_att", CardCategory.Attachment), 1);
            AttachTo(g, att, enemyHost, 1);

            Assert.IsTrue(att.IsAttached, "前置：这是附属，不是角色");
            Assert.AreEqual(1, att.ControllerId, "前置：附属由 P1 操控");
            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "前置：附属在附属区");
            Assert.AreEqual(1, g.ZoneManager.GetZoneCards(CardZone.AttachedZone, 1).Count,
                "前置：P1 的附属区确有这一张（否则是布置问题，不是候选收集问题）");

            Invoke(g, "DoPrepare");
            Settle(g);

            Assert.IsTrue(SealedOn(att, house), "★P1 的附属被封（漏掉 `含附属` 时 P1 一个候选都没有）");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "暗藏者不占用正面角色的候选资格");
            Assert.IsTrue(covert.IsCovert);
            Assert.IsFalse(att.IsAttached, "封印后结附关系已解除");
            Assert.IsFalse(enemyHost.AttachedCards?.Contains(att) ?? false, "宿主的结附列表里不再有它");
        }

        // ==================== ④ 赢取完整流程 ====================

        /// <summary>
        /// 7 张封印 ＋ 隐秘占优 ⇒ 结束步骤赢得本地区：旧 uid 注销、地区卡进 P1 计分区、
        /// 血肉之屋按"区内卡归位"回牌库底、其上封印牌回各自手牌。
        /// </summary>
        [Scenario("SCN-CQ033-WIN-AREA")]
        public void TestCQ033七张且隐秘占优_赢得本地区并走完整流程()
        {
            var g = NewGame();
            string areaUid = Area(g);
            var house = Field(g, LoadCq(HouseUid), 1);
            var seals = new List<CardInstance>();
            for (int i = 0; i < 7; i++) seals.Add(SealProbe(g, house, "seal_" + i));
            Assert.AreEqual(7, house.SealedCards.Count, "前置：7 张封印已就位");

            // 隐秘等级：P1 1 个【隐秘】，P2 0 ⇒ 严格高于
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(CouncilMarks.SecretLevelHigher(g.ZoneManager, 1), "前置：P1 隐秘等级高于对手");

            Invoke(g, "DoCleanup");
            Settle(g);

            Assert.AreEqual(0, g.AreaManager.GetSlotIndex(areaUid), "★本地区已被赢取（旧 uid 注销）");
            Assert.AreEqual(CardZone.Deck, house.CurrentZone, "★血肉之屋按区内卡归位回牌库底");
            bool landInScore = false;
            var score = g.ZoneManager.GetZoneCards(CardZone.ScoreZone, 1);
            foreach (var c in score)
            {
                if (c == null) continue;
                // 地区卡实例挂的是 `AreaCardData`（`PlayerTemplate` 为 null），两种都认
                if (c.AreaTemplate != null
                    || ((c.PlayerTemplate?.CategoryFlag ?? 0) & CardCategory.Land) != 0)
                    landInScore = true;
            }
            Assert.IsTrue(landInScore, $"★地区卡进了 P1 计分区（不是改个归属字段了事）；计分区现有 {score.Count} 张");
            foreach (var s in seals)
                Assert.AreEqual(CardZone.Hand, s.CurrentZone, "★封印牌随宿主离场按既有规则回各自手牌");
        }

        // ==================== ⑤ 六张不赢 ====================

        /// <summary>阈值是「七张**或更多**」：6 张即使隐秘占优也不赢（挡 `>=6` 这类写错）。</summary>
        [Scenario("SCN-CQ033-SIX-NO-WIN")]
        public void TestCQ033六张不赢()
        {
            var g = NewGame();
            string areaUid = Area(g);
            var house = Field(g, LoadCq(HouseUid), 1);
            for (int i = 0; i < 6; i++) SealProbe(g, house, "s6_" + i);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);

            Invoke(g, "DoCleanup");
            Settle(g);

            Assert.AreNotEqual(0, g.AreaManager.GetSlotIndex(areaUid), "6 张不满足『七张或更多』⇒ 地区仍在");
            Assert.AreEqual(CardZone.AreaZone, house.CurrentZone, "血肉之屋仍在场上");
        }

        // ==================== ⑥ 隐秘不占优不赢 ====================

        /// <summary>条件两半都要满足：7 张齐全但隐秘**落后**（P2 有 2 个【隐秘】）⇒ 不赢。</summary>
        [Scenario("SCN-CQ033-SECRET-NO-WIN")]
        public void TestCQ033七张但隐秘落后_不赢()
        {
            var g = NewGame();
            string areaUid = Area(g);
            var house = Field(g, LoadCq(HouseUid), 1);
            for (int i = 0; i < 7; i++) SealProbe(g, house, "s7b_" + i);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Secret, 2);
            Assert.IsFalse(CouncilMarks.SecretLevelHigher(g.ZoneManager, 1), "前置：P1 隐秘等级不高于对手");

            Invoke(g, "DoCleanup");
            Settle(g);

            Assert.AreNotEqual(0, g.AreaManager.GetSlotIndex(areaUid), "★隐秘不占优 ⇒ 不赢（7 张只是必要条件）");
            Assert.AreEqual(CardZone.AreaZone, house.CurrentZone, "血肉之屋仍在场上");
        }
    }
}
