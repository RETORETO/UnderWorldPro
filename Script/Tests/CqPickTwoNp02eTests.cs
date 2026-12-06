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
    /// 【NP02-E·2026-11-21】"选择两项，你可以重复选择同一项"原语 ＋ CQ028 咒欲之门落地验收。
    ///
    /// <para>用户口径（2026-11-21 Q6）：**一次选两个**，选完第一项若该项要目标就先取目标，再选第二项；
    /// 结算按顺序执行，**其中一项丢目标不影响另一项**。</para>
    ///
    /// <para>本套件守五件事：</para>
    /// <list type="number">
    /// <item>结构：`ModePickCount=2` ＋ 可重复 ＋ 四个分支各带子效果；② 是"地区＋墓地卡"双槽且 `SequentialSlots`；</item>
    /// <item>行为：① 碾六张 ＋ ④ 抓一张（两项都执行）；</item>
    /// <item>行为：重复选 ① 两次 ⇒ 碾十二张（证明"可重复"不是摆设）；</item>
    /// <item>行为：② 把墓地费用≤2 的角色放进**指定地区**，费用 3 的不在候选里；</item>
    /// <item>行为：③ 的目标在结算前离场，① 照常碾（丢一项不影响另一项）。</item>
    /// </list>
    ///
    /// <para>**为什么走 `PlayCard(..., modePicks)` 而不是直调 `ResolveEffect`**：多模式的落点在堆叠条目上
    /// （`StackEntry.ModePicks`），直调 `ResolveEffect` 根本测不到"两项各自的目标怎么被带过去、怎么被逐项结算"。
    /// 这条路径与 CQ004 档5 的 `PlayCard(..., multiChoices)` 同款（真实打出＋真实解栈）。</para>
    /// </summary>
    public class CqPickTwoNp02eTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        // ==================== rig ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261121 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat, int cost,
            CardColor color = CardColor.Black)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Defense = cat == CardCategory.Character ? 3 : 0,
                Colors = new Array<CardColor> { color },
                SubCategories = new Array<string>(),
                MagicDomains = new Array<MagicDomain>(),
            };
            t._effectsInjected = true;
            return t;
        }

        private static int Count(GameInitializer game, CardZone zone, int pid)
            => game.ZoneManager.GetZoneCards(zone, pid)?.Count ?? 0;

        /// <summary>给玩家 1 备好忠诚资产与法力（CQ028 的忠诚需求取卡面数据，不硬编码颜色/点数）。
        /// 每张资产提供 **1 点**该色（`GetColorLoyalty` 逐张计数，且不看横置状态）⇒ 需求几点就放几张。</summary>
        private static void PaySetup(GameInitializer game, PlayerCardData tmpl)
        {
            var req = tmpl.ColorLoyaltyRequirements != null && tmpl.ColorLoyaltyRequirements.Count > 0
                ? tmpl.ColorLoyaltyRequirements[0]
                : null;
            CardColor color = req?.Color ?? CardColor.Black;
            int need = req?.Amount ?? 1;
            for (int i = 0; i < need; i++)
                game.ZoneManager.MoveToAsset(
                    game.CardManager.CreateCardInstance(
                        Probe($"T_cq028_loy_{i}", CardCategory.Character, 1, color), 1), 1);
            game.PlayerManager.GrantTemporaryMana(1, 20);
        }

        private static StackModePick Pick(int modeIndex, params TargetChoice[] choices)
            => new StackModePick
            {
                ModeIndex = modeIndex,
                Choices = new List<TargetChoice>(choices),
            };

        private static bool Play(GameInitializer game, CardInstance card, List<StackModePick> picks)
            => game.TurnManager.PlayCard(1, card.UID, null, null, null, -1, null, null,
                false, false, false, -1, null, picks);

        private static void SettleAll(GameInitializer game)
        {
            var m = typeof(TurnManager).GetMethod("ResolveStackTop", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(m, "找不到 ResolveStackTop（改名了就更新本用例）");
            for (int guard = 0; guard < 40; guard++)
            {
                if (game.TurnManager.StackManagerRef == null || game.TurnManager.StackManagerRef.IsEmpty) return;
                m.Invoke(game.TurnManager, null);
            }
            Assert.IsTrue(false, "堆叠 40 轮仍未跑空");
        }

        /// <summary>把一个手牌里的 CQ028 打出并结算到底。</summary>
        private static CardInstance PlayCq028(GameInitializer game, List<StackModePick> picks, bool expectOk = true)
        {
            var tmpl = LoadCq("CQ028_zhouyuzhimen");
            Assert.IsNotNull(tmpl, "前置：加载 CQ028");
            PaySetup(game, tmpl);
            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(card, 1);
            bool ok = Play(game, card, picks);
            Assert.AreEqual(expectOk, ok, expectOk ? "前置：CQ028 成功打出" : "预期打不出去");
            if (ok) SettleAll(game);
            return card;
        }

        // ==================== 1 · 结构 ====================

        /// <summary>
        /// 结构：主效果选两项可重复，四个分支各由**子效果**承载（`EffectMode.Effect`），
        /// ② 是"地区 ＋ 墓地角色牌"双槽并顺序执行，③ 是单槽减防直到回合结束。
        ///
        /// ★转红方式：把 `ModePickCount` 改回 1／`ModePickRepeatable` 改 false／删掉某个分支的 `Effect`
        /// ⇒ 对应断言红。**只写 `ModePickCount=2` 而分支仍用 `Target`+`Actions` 不算落地**：
        /// 那样 ② 只能锁一个目标，`PutToArea` 推不出地区。
        /// </summary>
        [Scenario("SCN-NP02E-CQ028-STRUCT")]
        public void TestCq028_结构_两项可重复且每项带子效果()
        {
            var t = LoadCq("CQ028_zhouyuzhimen");
            var eff = Find(t, "CQ028_PickTwo");
            Assert.IsNotNull(eff, "主效果 CQ028_PickTwo 存在");

            Assert.AreEqual(2, eff.ModePickCount, "选两项");
            Assert.IsTrue(eff.ModePickRepeatable, "可以重复选择同一项");
            Assert.IsTrue(eff.HasMultiModePick, "走多模式路径");
            Assert.AreEqual(4, eff.Modes.Count, "四个分支");

            for (int i = 0; i < eff.Modes.Count; i++)
            {
                var m = eff.Modes[i];
                Assert.IsNotNull(m, $"分支{i + 1} 存在");
                Assert.IsNotNull(m.Effect, $"分支{i + 1}（{m.Label}）必须有子效果 —— 否则每项只能锁一个目标");
                Assert.IsFalse(string.IsNullOrEmpty(m.Label), $"分支{i + 1} 有选择窗标签");
            }

            // ① 碾六张（无目标）
            var b1 = eff.Modes[0].Effect;
            Assert.AreEqual(ActionVerb.MillTopToGraveyard, b1.Actions[0].Verb, "① 碾牌库顶");
            Assert.AreEqual("6", b1.Actions[0].Args[0], "① 六张");

            // ② 地区槽 ＋ 墓地角色牌槽，顺序执行，动作取槽2
            var b2 = eff.Modes[1].Effect;
            Assert.IsTrue(b2.SequentialSlots, "② 必须顺序槽执行（否则 Validate 会把'结算期不合法的目标'升级成整项不结算）");
            Assert.AreEqual(2, b2.TargetSlots.Count, "② 两个锁定目标：地区 ＋ 墓地角色牌");
            Assert.AreEqual(TargetKind.Area, b2.TargetSlots[0].Spec.Kind, "② 槽1＝目标地区");
            Assert.AreEqual(TargetKind.Graveyard, b2.TargetSlots[1].Spec.Kind, "② 槽2＝墓地");
            Assert.IsTrue((b2.TargetSlots[1].Spec.Filter ?? "").Contains("费用<=2", System.StringComparison.Ordinal),
                "② 槽2 限定印刷费用≤2");
            Assert.AreEqual(ActionVerb.PutToArea, b2.Actions[0].Verb, "② 落点用 PutToArea");
            Assert.AreEqual(2, b2.Actions[0].TargetSlot, "② 动作取槽2（卡），地区来自槽1");

            // ③ 单槽减防，直到回合结束
            var b3 = eff.Modes[2].Effect;
            Assert.IsTrue(b3.SequentialSlots, "③ 顺序槽执行");
            Assert.AreEqual(1, b3.TargetSlots.Count, "③ 一个目标角色");
            Assert.AreEqual("防御", b3.Actions[0].Args[0], "③ 改防御");
            Assert.AreEqual("-1", b3.Actions[0].Args[1], "③ -1");
            Assert.AreEqual("直到回合结束", b3.Duration, "③ 期限到回合结束");

            // ④ 抓一张
            Assert.AreEqual(ActionVerb.Draw, eff.Modes[3].Effect.Actions[0].Verb, "④ 抓牌");
        }

        // ==================== 2 · 两项都执行 ====================

        /// <summary>
        /// ① ＋ ④：牌库顶六张进墓地，且**额外抓一张**。
        /// 墓地增量 ＝ 6（碾） ＋ 1（事务卡自身结算后进墓地）。
        ///
        /// ★转红方式：`ResolveMultiModePicks` 只跑第一项 / 把 `entry.ModePicks` 漏写入堆 ⇒ 增量对不上。
        /// </summary>
        [Scenario("SCN-NP02E-CQ028-MILL-AND-DRAW")]
        public void TestCq028_选碾六加抓一()
        {
            var game = NewGame();
            int deckBefore = Count(game, CardZone.Deck, 1);
            int graveBefore = Count(game, CardZone.Graveyard, 1);
            int handBefore = Count(game, CardZone.Hand, 1);
            Assert.IsTrue(deckBefore >= 8, $"前置：牌库至少 8 张（实得 {deckBefore}）");

            PlayCq028(game, new List<StackModePick> { Pick(0), Pick(3) });

            Assert.AreEqual(graveBefore + 6 + 1, Count(game, CardZone.Graveyard, 1),
                "墓地 ＝ 原墓地 ＋ 碾的六张 ＋ 事务卡自身");
            // 手牌：+1（本卡入手） -1（打出） +1（抓一张） ⇒ 净 +1（基准取在**建卡之前**）
            Assert.AreEqual(handBefore + 1, Count(game, CardZone.Hand, 1),
                "手牌净 +1：打出的那张被抓住的那张补回来");
            Assert.AreEqual(deckBefore - 6 - 1, Count(game, CardZone.Deck, 1),
                "牌库 ＝ 原牌库 - 六张碾 - 一张抓");
        }

        // ==================== 3 · 可重复 ====================

        /// <summary>
        /// ① ＋ ①：同一条分支选两次 ⇒ 碾十二张。
        /// 这条**专门守"可重复"**：若实现里按"已选过就置灰/去重"，第二次会被吞掉，增量只有 6。
        ///
        /// ★转红方式：把 `ModePickRepeatable` 置 false（打出会被拒）或结算侧按 `HashSet` 去重 ⇒ 本用例红。
        /// </summary>
        [Scenario("SCN-NP02E-CQ028-REPEAT")]
        public void TestCq028_重复选同一项碾十二张()
        {
            var game = NewGame();
            int deckBefore = Count(game, CardZone.Deck, 1);
            int graveBefore = Count(game, CardZone.Graveyard, 1);
            Assert.IsTrue(deckBefore >= 14, $"前置：牌库至少 14 张（实得 {deckBefore}）");

            PlayCq028(game, new List<StackModePick> { Pick(0), Pick(0) });

            Assert.AreEqual(graveBefore + 12 + 1, Count(game, CardZone.Graveyard, 1),
                "两次 ① ⇒ 碾十二张 ＋ 事务卡自身");
        }

        // ==================== 4 · 双槽：墓地角色按费用上限进场到指定地区 ====================

        /// <summary>
        /// ② ＋ ④：墓地里的**费用 2 角色**进场到**指定地区**；费用 3 的那张必须留在墓地。
        /// 另外直接查候选收集，证明"费用≤2"是**筛选**而不是恰好只有一张。
        ///
        /// ★转红方式：把 ② 的 `Filter` 去掉「费用<=2」⇒ 费用 3 也进候选 ⇒ 候选断言红；
        /// 把 `PutToArea` 的 `TargetSlot` 改成 1（地区槽）⇒ 卡不会动。
        /// </summary>
        [Scenario("SCN-NP02E-CQ028-GRAVEYARD-REVIVE")]
        public void TestCq028_墓地角色按费用上限进场到指定地区()
        {
            var game = NewGame();
            var cheap = game.CardManager.CreateCardInstance(
                Probe("T_cq028_cheap", CardCategory.Character, 2), 1);
            game.ZoneManager.MoveToGraveyard(cheap, 1);
            var pricy = game.CardManager.CreateCardInstance(
                Probe("T_cq028_pricy", CardCategory.Character, 3), 1);
            game.ZoneManager.MoveToGraveyard(pricy, 1);

            var tmpl = LoadCq("CQ028_zhouyuzhimen");
            var eff = Find(tmpl, "CQ028_PickTwo");
            var sub2 = eff.Modes[1].Effect;

            // 候选：只应有费用 2 那张（费用 3 被 Filter 挡掉）
            var cand = MultiTargetSlots.CollectSlot(sub2, 1, 1, new List<TargetChoice>(),
                game.ZoneManager, game.CardManager, game.PlayerManager, null, game.TurnManager.AreaManagerRef);
            Assert.AreEqual(1, cand.Cards.Count, $"墓地候选只应有费用≤2 的角色（实得 {cand.Cards.Count}）");
            Assert.AreEqual(cheap.UID, cand.Cards[0].UID, "候选就是费用 2 那张");

            string area = game.TurnManager.AreaManagerRef.GetOrderedAreaUids()[0];
            PlayCq028(game, new List<StackModePick>
            {
                Pick(1, TargetChoice.Area(area), TargetChoice.Card(cheap.UID)),
                Pick(3),
            });

            Assert.AreEqual(CardZone.AreaZone, cheap.CurrentZone, "费用 2 的角色已进场");
            Assert.AreEqual(area, cheap.ZoneDetailId, "进的是选定的那个地区");
            Assert.AreEqual(CardZone.Graveyard, pricy.CurrentZone, "费用 3 的角色留在墓地");
        }

        // ==================== 5 · 丢一项不影响另一项 ====================

        /// <summary>
        /// ③ ＋ ①：③ 的目标角色在**结算前**离场（进墓地）⇒ ③ 的动作跳过，① 照常碾六张。
        ///
        /// 这条是用户 Q6 原话的守门：「结算按顺序执行，其中一个丢目标不影响另一个」。
        ///
        /// ★转红方式：把多模式结算改成"任一项目标丢失就整条不结算"（即误用
        /// `MultiTargetSlots.Validate` 而不是 `ValidateCountsOnly`／把子效果的 `SequentialSlots` 置 false）
        /// ⇒ 墓地增量不到 7，本用例红。
        /// </summary>
        [Scenario("SCN-NP02E-CQ028-LOST-TARGET-INDEPENDENT")]
        public void TestCq028_一项丢目标不影响另一项()
        {
            var game = NewGame();
            string area = game.TurnManager.AreaManagerRef.GetOrderedAreaUids()[0];
            var victim = game.CardManager.CreateCardInstance(
                Probe("T_cq028_victim", CardCategory.Character, 1), 1);
            game.ZoneManager.MoveToArea(victim, area, 1);
            game.EffectEngine.RegisterPersistent(victim);

            // 选 ③（目标＝victim）＋ ①
            var tmpl = LoadCq("CQ028_zhouyuzhimen");
            PaySetup(game, tmpl);
            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(card, 1);

            int graveBefore = Count(game, CardZone.Graveyard, 1);
            int deckBefore = Count(game, CardZone.Deck, 1);

            bool ok = Play(game, card, new List<StackModePick>
            {
                Pick(2, TargetChoice.Card(victim.UID)),
                Pick(0),
            });
            Assert.IsTrue(ok, "前置：CQ028 成功入堆叠（目标在**入堆时**还是合法的）");

            // 结算前让 ③ 的目标离场 ⇒ 该项目标丢失
            game.CardManager.MoveCardToGraveyard(victim);

            SettleAll(game);

            Assert.AreEqual(graveBefore + 1 + 6 + 1, Count(game, CardZone.Graveyard, 1),
                "① 照常碾六张（＋离场的 victim ＋事务卡自身）—— 丢目标的那一项不能拖垮整条");
            // 本用例选的是「③ ＋ ①」，**没有抓牌分支** ⇒ 牌库只少六张（碾）
            Assert.AreEqual(deckBefore - 6, Count(game, CardZone.Deck, 1), "牌库只少六张碾（本用例没选抓牌）");
        }
    }
}
