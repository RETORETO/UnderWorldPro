using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ 卡效果·批 E】抓牌 / 弃牌 / 牌库顶入墓族（2026-11-03）。
    /// 这一批的**同一组原语**＝"牌在区域之间挪动"：死亡触发（自卡死亡）、磨牌（每位/目标玩家的牌库顶）、
    /// 墓地→牌库底、墓地→手牌。本批给四个原语补了缺口：
    ///  · `EffectData.EventCardMustBeSelf`（「死亡触发」＝**本卡自己**死，全库 20 张同族）；
    ///  · `MillTopToGraveyard` 的 `Args[1]`＝**谁**（`每位玩家` / `目标玩家`，走 `ResolvePlayerSide`）；
    ///  · `MoveToZone` 目标为空时上报失败（供"然后"从属段跳过，XQ049 FAQ）；
    ///  · `CardCostSpec.AsDiscard`（"弃一张手牌"作为发动代价，走唯一弃牌出口广播 `OnDiscard`）。
    ///
    /// 覆盖：XQ012 暴躁血仆、XQ017 祭品、XQ036 圣甲虫的清理员、XQ038 金特·易卜拉欣、XQ049 葬礼。
    /// </summary>
    public class XQCardBatchETests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261106 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, int defense = 2, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = defense,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static void PlayableFor(GameInitializer game, int pid, CardColor color, int mana)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
            for (int i = 0; i < mana; i++)
            {
                var assetTpl = new PlayerCardData
                {
                    UID = $"T_xqe_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                assetTpl.Colors.Add(color);
                assetTpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(assetTpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        /// <summary>推堆叠：固定次数让过（不早退——响应窗口要双方各自让过才结算）。</summary>
        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static CardInstance CardInHand(GameInitializer game, string uid, int pid)
        {
            var c = game.CardManager.CreateCardInstance(Load(uid), pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static CardInstance ProbeInHand(GameInitializer game, string uid, int pid)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid), pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static CardInstance Grave(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToGraveyard(c, pid);
            return c;
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        private static int DeckCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Deck, pid).Count;

        private static int GraveCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Graveyard, pid).Count;

        // ==================== ① XQ012 暴躁血仆（死亡触发：目标玩家弃一张手牌） ====================

        /// <summary>结构：死亡触发 + **只认自身** + 玩家目标（任意）+ 弃牌走"目标玩家"。</summary>
        public void TestXQ012_结构_死亡触发只认自身且令目标玩家弃牌()
        {
            var tmpl = Load("XQ012_baozaoxuepu");
            var e = Find(tmpl, "XQ012_1_DiscardOnSelfDeath");
            Assert.IsNotNull(e, "应有『死亡触发：目标玩家弃一张手牌』");
            Assert.AreEqual(EffectTiming.OnCardDied, e.Timing, "死亡触发");
            Assert.IsTrue(e.EventCardMustBeSelf,
                "**『死亡触发』＝本卡自己死亡**：OnCardDied 的收集会扫全场卡，缺这道门禁全场的『死亡触发』都会响");
            Assert.IsFalse(e.Forced, "卡文只写『死亡触发：』、无『强制』⇒ 可放弃（十问 §三-3）");
            Assert.AreEqual(TargetKind.Player, e.Target.Kind, "目标＝玩家（不是卡）");
            Assert.IsTrue(e.Target.NeedsSelection, "玩家目标需选定（K24：入堆叠时锁定）");
            Assert.IsTrue(e.Target.Restrictions == null || e.Target.Restrictions.Count == 0,
                "卡文只写『目标玩家』⇒ 任意玩家（含自己），不得加 Restrictions");

            Assert.AreEqual(1, e.Actions.Count, "只一条动作");
            Assert.AreEqual(ActionVerb.Discard, e.Actions[0].Verb, "动作＝弃牌");
            Assert.AreEqual("1", e.Actions[0].Args[0], "弃一张");
            Assert.AreEqual("目标玩家", e.Actions[0].Args[1], "**由目标玩家弃**（不是发动者）");
            Assert.AreEqual("自选", e.Actions[0].Args[2], "由该玩家自己选弃哪张");
        }

        /// <summary>行为：自己死亡 ⇒ 目标玩家（对手）弃一张手牌，发动者手牌不动。</summary>
        [Scenario("SCN-XQ012-ADMISSION-7A889C942C")]
        public void TestXQ012_自己死亡时目标玩家弃一张手牌()
        {
            var game = NewGame();
            var choiceProbe = TestGateway.InstallAny(game, new ChoiceProbe(new AutoAnswerGateway(), game.EffectEngine));   // 玩家目标取首个候选＝**对手**（Collect：他人优先）
            var a0 = Area(game, 0);

            var self = OnField(game, Load("XQ012_baozaoxuepu"), 1, a0);
            ProbeInHand(game, "T_xqe_012_p1h", 1);
            ProbeInHand(game, "T_xqe_012_p2h", 2);

            int hand1Before = HandCount(game, 1);
            int hand2Before = HandCount(game, 2);

            game.CardManager.ResolveDeath(self, CardManager.DeathCause.Destroy);
            ResolveStack(game);

            Assert.AreEqual(hand2Before - 1, HandCount(game, 2), "**目标玩家（对手）弃掉了 1 张手牌**");
            Assert.AreEqual(hand1Before, HandCount(game, 1), "发动者（目标选择的另一端）手牌不动");
            Assert.AreEqual(CardZone.Graveyard, self.CurrentZone, "前置：暴躁血仆已进墓地");
            foreach (var row in choiceProbe.ForSource("XQ012"))
                Godot.GD.Print($"[XQ-ADMISSION-CHOICE] XQ012 {row.Kind} {row.EffectId} {row.Timing} {row.Phase}");
            ChoiceSpecAssert.Verify(choiceProbe, "XQ012");
        }

        /// <summary>负例方向：**别的卡**死亡 ⇒ 本卡不触发（门禁 `EventCardMustBeSelf` 的实际效力）。</summary>
        [Scenario("SCN-XQ012-ADMISSION-F9D0D1997A")]
        public void TestXQ012_别的卡死亡不触发()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            OnField(game, Load("XQ012_baozaoxuepu"), 1, a0);       // 暴躁血仆留在场上
            var other = OnField(game, Probe("T_xqe_012_other"), 2, a0);
            ProbeInHand(game, "T_xqe_012_p1h2", 1);
            ProbeInHand(game, "T_xqe_012_p2h2", 2);

            int hand1Before = HandCount(game, 1);
            int hand2Before = HandCount(game, 2);

            game.CardManager.ResolveDeath(other, CardManager.DeathCause.Destroy);   // 死的是**别人**
            ResolveStack(game);

            Assert.AreEqual(hand1Before, HandCount(game, 1), "别人死亡不该让本方弃牌");
            Assert.AreEqual(hand2Before, HandCount(game, 2), "别人死亡不该让对手弃牌");
            Assert.IsTrue(game.StackManager.IsEmpty, "无触发入栈");
        }

        // ==================== ② XQ017 祭品（死亡触发：抓一张，然后弃一张手牌） ====================

        /// <summary>结构：死亡触发只认自身；动作＝先抓后弃，弃牌为"然后"从属段。</summary>
        public void TestXQ017_结构_死亡触发抓一弃一()
        {
            var tmpl = Load("XQ017_jipin");
            var e = Find(tmpl, "XQ017_1_DrawThenDiscardOnSelfDeath");
            Assert.IsNotNull(e, "应有『死亡触发：抓一张牌，然后弃一张手牌』");
            Assert.AreEqual(EffectTiming.OnCardDied, e.Timing, "死亡触发");
            Assert.IsTrue(e.EventCardMustBeSelf, "『死亡触发』＝本卡自己死亡");
            Assert.AreEqual(2, e.Actions.Count, "两条动作：抓牌 → 弃牌");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[0].Verb, "**先抓牌**");
            Assert.AreEqual("1", e.Actions[0].Args[0], "抓一张");
            Assert.AreEqual(ActionVerb.Discard, e.Actions[1].Verb, "再弃牌");
            Assert.AreEqual("自己", e.Actions[1].Args[1], "由**自己**弃（不是目标玩家）");
            Assert.IsTrue(e.Actions[1].ThenDependent, "卡文『然后』⇒ 从属段");
        }

        /// <summary>行为：自己死亡 ⇒ 抓一张 + 弃一张（手牌净数不变、牌库 −1、墓地 +1）。</summary>
        [Scenario("SCN-XQ017-1-NORMAL")]
        [Scenario("SCN-XQ017-ADMISSION-0C16A707EB")]
        public void TestXQ017_自己死亡时抓一张弃一张()
        {
            var game = NewGame();
            var choiceProbe = TestGateway.InstallAny(game, new ChoiceProbe(new AutoAnswerGateway(), game.EffectEngine));
            var a0 = Area(game, 0);

            var self = OnField(game, Load("XQ017_jipin"), 1, a0);
            ProbeInHand(game, "T_xqe_017_h", 1);

            int handBefore = HandCount(game, 1);
            int deckBefore = DeckCount(game, 1);
            int graveBefore = GraveCount(game, 1);

            game.CardManager.ResolveDeath(self, CardManager.DeathCause.Destroy);
            ResolveStack(game);

            Assert.AreEqual(deckBefore - 1, DeckCount(game, 1), "**抓了一张牌**");
            Assert.AreEqual(handBefore, HandCount(game, 1), "手牌净数不变：+1（抓）−1（弃）");
            Assert.AreEqual(graveBefore + 2, GraveCount(game, 1), "墓地 +2：祭品自身 + 被弃的那张");
            foreach (var row in choiceProbe.ForSource("XQ017"))
                Godot.GD.Print($"[XQ-ADMISSION-CHOICE] XQ017 {row.Kind} {row.EffectId} {row.Timing} {row.Phase}");
            ChoiceSpecAssert.Verify(choiceProbe, "XQ017");
        }

        // ==================== ③ XQ036 圣甲虫的清理员（进场触发：每位玩家牌库顶四张入墓） ====================

        /// <summary>结构：进场触发 + 磨牌"每位玩家"4 张。</summary>
        public void TestXQ036_结构_进场磨每位玩家四张()
        {
            var tmpl = Load("XQ036_shengjiachongdeqingliyuan");
            var e = Find(tmpl, "XQ036_1_MillFourEachOnEnter");
            Assert.IsNotNull(e, "应有『进场触发：将每位玩家牌库顶的四张牌置于该玩家的墓地』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "进场触发");
            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            var a = e.Actions[0];
            Assert.AreEqual(ActionVerb.MillTopToGraveyard, a.Verb, "动作＝磨牌（置入墓地，**不是消灭**）");
            Assert.AreEqual("4", a.Args[0], "四张");
            Assert.AreEqual("每位玩家", a.Args[1], "**每位玩家各自磨自己的牌库**");
        }

        /// <summary>行为：进场 ⇒ 双方牌库各 −4、墓地各 +4。</summary>
        [Scenario("SCN-XQ036-ADMISSION-ED92DDE769")]
        public void TestXQ036_进场后双方牌库各少四张()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            int d1 = DeckCount(game, 1), d2 = DeckCount(game, 2);
            int g1 = GraveCount(game, 1), g2 = GraveCount(game, 2);

            OnField(game, Load("XQ036_shengjiachongdeqingliyuan"), 1, a0);
            ResolveStack(game);

            Assert.AreEqual(d1 - 4, DeckCount(game, 1), "发动方牌库 −4");
            Assert.AreEqual(d2 - 4, DeckCount(game, 2), "**对手牌库也 −4**（每位玩家）");
            Assert.AreEqual(g1 + 4, GraveCount(game, 1), "发动方墓地 +4");
            Assert.AreEqual(g2 + 4, GraveCount(game, 2), "**对手墓地 +4（进的是该玩家自己的墓地）**");
        }

        [Scenario("SCN-XQ036-MILLS-WM095-AND-CHECKS-XG022-SECRET")]
        public void TestXQ036_双方磨牌后电台可触发且马图塔仅按本方隐秘触发()
        {
            foreach (bool hasSecret in new[] { false, true })
            {
                var game = NewGame();
                TestGateway.Install(game, new AutoAnswerGateway());
                var radio = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM095_wuyediantai"), 1);
                var matuta = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG022_matutapadukeni"), 2);
                game.TurnManager.ReturnCardToDeck(radio, 1, toTop: true);
                game.TurnManager.ReturnCardToDeck(matuta, 2, toTop: true);
                // 负例仍让另一席有隐秘，确认不会错读磨牌效果的发动者。
                CouncilMarks.Add(game.ZoneManager, game.CardManager, hasSecret ? 2 : 1, CouncilMarks.Secret, 1);

                var cleaner = OnField(game, Load("XQ036_shengjiachongdeqingliyuan"), 1, Area(game, 0));
                ResolveStack(game);

                Assert.AreEqual(CardZone.SealedZone, radio.CurrentZone, "午夜电台被实际磨入墓地后应触发传闻");
                Assert.AreEqual(cleaner, radio.SealedBy);
                Assert.AreEqual(hasSecret ? CardZone.SealedZone : CardZone.Graveyard, matuta.CurrentZone,
                    "马图塔仅在自己的秘社有隐秘时触发传闻");
                if (hasSecret) Assert.AreEqual(cleaner, matuta.SealedBy);
                Assert.IsTrue(game.StackManager.IsEmpty);
            }
        }

        // ==================== ④ XQ038 金特·易卜拉欣（进场磨目标玩家 3 张 ／ 行动2横置弃牌换墓地球） ====================

        /// <summary>结构：进场触发磨"目标玩家"3 张；行动能力＝费用 2 + 横置 + **弃一张手牌**（AsDiscard）。</summary>
        public void TestXQ038_结构_进场磨目标玩家与行动弃牌代价()
        {
            var tmpl = Load("XQ038_jinteyibolaxin");

            var enter = Find(tmpl, "XQ038_1_MillThreeTargetPlayerOnEnter");
            Assert.IsNotNull(enter, "应有『进场触发：将目标玩家牌库顶的三张牌置于其墓地』");
            Assert.AreEqual(EffectTiming.EnterTrigger, enter.Timing, "进场触发");
            Assert.AreEqual(TargetKind.Player, enter.Target.Kind, "目标＝玩家");
            Assert.AreEqual("3", enter.Actions[0].Args[0], "三张");
            Assert.AreEqual("目标玩家", enter.Actions[0].Args[1], "**磨的是目标玩家的牌库**");

            var act = Find(tmpl, "XQ038_2_GraveyardCharacterToHand");
            Assert.IsNotNull(act, "应有『行动2，横置，弃一张手牌：将你墓地中的目标角色牌置于你的手中』");
            Assert.AreEqual(EffectTiming.CharacterActivated, act.Timing, "角色自身的激活能力");
            Assert.AreEqual("行动", act.ActivateWindow, "『行动』窗");
            Assert.AreEqual(2, act.Cost, "**『行动2』的 2 就是费用**");
            Assert.IsTrue(act.ActivateCondition != null && act.ActivateCondition.Contains("横置"), "横置本卡");
            Assert.IsNotNull(act.CardCost, "**『弃一张手牌』是发动代价**");
            Assert.AreEqual("手牌", act.CardCost.FromZone, "代价从**手牌**取");
            Assert.AreEqual(1, act.CardCost.Count, "弃一张");
            Assert.IsTrue(act.CardCost.AsDiscard, "**这是『弃』，不是『置入墓地』**（要广播 OnDiscard）");
            Assert.AreEqual(TargetKind.Graveyard, act.Target.Kind, "目标＝墓地");
            Assert.AreEqual("类别:角色", act.Target.Filter, "只取角色牌");
            Assert.IsTrue(act.Target.Restrictions.Contains(TargetRestriction.Friendly), "『**你**墓地』");
            Assert.AreEqual(ActionVerb.MoveToZone, act.Actions[0].Verb, "去向＝手牌");
            Assert.AreEqual("手牌", act.Actions[0].Args[1], "置于**你的手中**");
        }

        /// <summary>行为：进场 ⇒ 只有**目标玩家（对手）**的牌库 −3、墓地 +3，发动方牌库不动。</summary>
        [Scenario("SCN-XQ038-ADMISSION-A98E88AB65")]
        public void TestXQ038_进场只磨目标玩家的牌库()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());   // 玩家目标首个候选＝对手
            var a0 = Area(game, 0);

            int d1 = DeckCount(game, 1), d2 = DeckCount(game, 2);
            int g1 = GraveCount(game, 1), g2 = GraveCount(game, 2);

            OnField(game, Load("XQ038_jinteyibolaxin"), 1, a0);
            ResolveStack(game);

            Assert.AreEqual(d2 - 3, DeckCount(game, 2), "**目标玩家（对手）牌库 −3**");
            Assert.AreEqual(g2 + 3, GraveCount(game, 2), "**进的是该玩家的墓地**");
            Assert.AreEqual(d1, DeckCount(game, 1), "发动方牌库不动");
            Assert.AreEqual(g1, GraveCount(game, 1), "发动方墓地不动");
        }

        /// <summary>行为：发动行动能力 ⇒ 弃一张手牌（进墓地）、横置、墓地角色牌回到手中。</summary>
        [Scenario("SCN-XQ038-ADMISSION-68E7B20763")]
        public void TestXQ038_合法角色支付二横置弃一后回手()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 5);       // XQ038 Colors=[7]＝Black
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var actor = OnField(game, Load("XQ038_jinteyibolaxin"), 1, a0);
            ResolveStack(game);   // 进场触发（磨对手 3 张）必须结算完，否则堆叠非空 ⇒ 行动能力不可发动
            var handCard = ProbeInHand(game, "T_xqe_038_cost", 1);
            var graveChar = game.CardManager.CreateCardInstance(Probe("T_xqe_038_gc"), 1);
            game.ZoneManager.MoveToGraveyard(graveChar, 1);

            int handBefore = HandCount(game, 1);
            int graveBefore = GraveCount(game, 1);

            var e = Find(Load("XQ038_jinteyibolaxin"), "XQ038_2_GraveyardCharacterToHand");
            // 显式指定"弃哪一张手牌"：不传就走确定性兜底取**手牌区第一张**（起手牌），
            // 那样断言会落到别的牌上（本轮实测踩到）——代价选择必须由用例钉住。
            Assert.IsTrue(
                game.EffectEngine.ActivateAbility(actor, e, graveChar, -1, null, null, null, null,
                    new List<string> { handCard.UID }),
                "『行动2，横置，弃一张手牌』应能发动");
            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, handCard.CurrentZone, "**弃掉了那张手牌**（进墓地）");
            Assert.AreEqual(handBefore, HandCount(game, 1), "手牌净额不变：−1（弃牌代价）+1（墓地角色牌回到手中）");
            Assert.AreEqual(graveBefore, GraveCount(game, 1), "墓地净额不变：+1（弃牌代价）−1（角色牌离开墓地）");
            Assert.AreEqual(CardZone.Hand, graveChar.CurrentZone, "**墓地中的角色牌回到手中**");
            Assert.IsTrue(actor.IsTapped, "横置本角色（发动代价）");
        }

        // ==================== 【FIX05·2026-11-14】XQ038 墓地目标：候选／投影／权威／结算贯通 ====================

        /// <summary>
        /// 目标声明 ＝ `Graveyard + Friendly + Filter="类别:角色"`：
        /// 真实角色可选中；**本方墓地的事务／附属**与**敌方墓地角色**都不得成为候选。
        /// 旧实现只有 `TargetZonePool` 消费 Filter，`IsLegalActivateTarget` 只查 Restrictions ⇒ 三类全放行。
        /// </summary>
        [Scenario("SCN-XQ038-ADMISSION-26233C0281")]
        public void TestXQ038_仅本方墓地角色可选()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var actor = OnField(game, Load("XQ038_jinteyibolaxin"), 1, a0);
            ResolveStack(game);

            var goodChar = Grave(game, Probe("T_fix05_good_char"), 1);
            var sorcery = Probe("T_fix05_sorcery"); sorcery.CategoryFlag = CardCategory.Sorcery;
            var sorceryInst = Grave(game, sorcery, 1);
            var attachment = Probe("T_fix05_attachment"); attachment.CategoryFlag = CardCategory.Attachment;
            var attachmentInst = Grave(game, attachment, 1);
            var enemyChar = Grave(game, Probe("T_fix05_enemy_char"), 2);

            var e = Find(Load("XQ038_jinteyibolaxin"), "XQ038_2_GraveyardCharacterToHand");
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(actor, e, goodChar, game.CardManager, game.PlayerManager),
                "本方墓地的**角色牌**是合法目标");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(actor, e, sorceryInst, game.CardManager, game.PlayerManager),
                "墓地的**事务牌**不是『角色牌』（Filter 必须生效）");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(actor, e, attachmentInst, game.CardManager, game.PlayerManager),
                "墓地的**附属牌**不是『角色牌』（Filter 必须生效）");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(actor, e, enemyChar, game.CardManager, game.PlayerManager),
                "**敌方**墓地角色不是『你墓地』（Friendly 必须生效）");
        }

        /// <summary>
        /// 伪造上行：直接把墓地事务当目标送进权威 `ActivateAbility` ⇒ 必须在**扣费／横置／弃牌之前**拒绝，
        /// 且堆叠为空、手牌不少、费用不减（旧实现会一路付完代价才在结算期判大类）。
        /// </summary>
        [Scenario("SCN-XQ038-ADMISSION-B781DE3066")]
        public void TestXQ038_伪造非角色目标发动前拒绝且无代价()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var actor = OnField(game, Load("XQ038_jinteyibolaxin"), 1, a0);
            ResolveStack(game);
            var handCard = ProbeInHand(game, "T_fix05_forge_cost", 1);
            var sorcery = Probe("T_fix05_forge_sorcery"); sorcery.CategoryFlag = CardCategory.Sorcery;
            var forged = Grave(game, sorcery, 1);

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            int handBefore = HandCount(game, 1);

            var e = Find(Load("XQ038_jinteyibolaxin"), "XQ038_2_GraveyardCharacterToHand");
            Assert.IsFalse(game.EffectEngine.ActivateAbility(actor, e, forged, -1, null, null, null, null,
                    new List<string> { handCard.UID }),
                "伪造的墓地事务目标必须在发动前被拒绝");

            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "费用未付");
            Assert.IsFalse(actor.IsTapped, "未被横置");
            Assert.AreEqual(handBefore, HandCount(game, 1), "未弃手牌");
            Assert.AreEqual(0, game.StackManager.Entries.Count, "未入堆叠");
        }

        /// <summary>发射后目标版本变化（换身份）⇒ 结算不得把新身份拉回手里（保留原目标版本锁）。</summary>
        [Scenario("SCN-XQ038-ADMISSION-6DF07C8C69")]
        public void TestXQ038_目标变版不拉回新身份()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var actor = OnField(game, Load("XQ038_jinteyibolaxin"), 1, a0);
            ResolveStack(game);
            var handCard = ProbeInHand(game, "T_fix05_version_cost", 1);
            var graveChar = Grave(game, Probe("T_fix05_version_char"), 1);

            var e = Find(Load("XQ038_jinteyibolaxin"), "XQ038_2_GraveyardCharacterToHand");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(actor, e, graveChar, -1, null, null, null, null,
                    new List<string> { handCard.UID }),
                "合法目标应能发动");
            graveChar.BumpVersion();       // 入栈后换了身份

            ResolveStack(game);
            Assert.AreEqual(CardZone.Graveyard, graveChar.CurrentZone,
                "目标已变版 ⇒ 不得把新身份拉回手（原目标版本锁仍生效）");
        }

        // ==================== ⑤ XQ049 葬礼（快速行动：墓地牌回牌库底，然后抓一张） ====================

        /// <summary>结构：事务卡即结算 + 快速（响应）档 + 目标＝任一玩家墓地 + "然后抓一张"是从属段。</summary>
        public void TestXQ049_结构_快速行动放回牌库底然后抓牌()
        {
            var tmpl = Load("XQ049_zangli");
            var e = Find(tmpl, "XQ049_1_GraveyardToDeckBottomThenDraw");
            Assert.IsNotNull(e, "应有『快速行动：将任一玩家墓地中的目标牌置于其拥有者的牌库底，然后抓一张牌』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出即结算");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "『**快速**行动』⇒ 响应档");
            Assert.AreEqual(TargetKind.Graveyard, e.Target.Kind, "目标＝墓地");
            Assert.IsTrue(e.Target.Restrictions == null || e.Target.Restrictions.Count == 0,
                "『**任一玩家**墓地』⇒ 不加 Friendly/Enemy 限制");

            Assert.AreEqual(2, e.Actions.Count, "两条动作：放回牌库底 → 抓牌");
            Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[0].Verb, "先移动");
            Assert.AreEqual("牌库底", e.Actions[0].Args[1], "去向＝牌库底");
            Assert.AreEqual("拥有者", e.Actions[0].Args[3], "**进其拥有者的牌库**（不是你的）");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[1].Verb, "再抓牌");
            Assert.IsTrue(e.Actions[1].ThenDependent, "FAQ：放不回去就**不抓牌** ⇒ 从属段");
        }

        /// <summary>行为：对手墓地的一张牌 ⇒ 回到**其拥有者**牌库底，并且你抓一张。</summary>
        [Scenario("SCN-XQ049-ADMISSION-79055B1D44")]
        public void TestXQ049_墓地牌回到拥有者牌库底并抓一张()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Brown, 5);
            TestGateway.Install(game, new AutoAnswerGateway());

            var dead = game.CardManager.CreateCardInstance(Probe("T_xqe_049_dead"), 2);   // **对手**墓地的牌
            game.ZoneManager.MoveToGraveyard(dead, 2);

            var card = CardInHand(game, "XQ049_zangli", 1);
            int deck1Before = DeckCount(game, 1);
            int deck2Before = DeckCount(game, 2);
            int grave2Before = GraveCount(game, 2);

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, dead.UID),
                "前置：打出葬礼（费用 1 / 棕已备齐、目标已传）");
            ResolveStack(game);

            Assert.AreEqual(grave2Before - 1, GraveCount(game, 2), "那张牌离开了对手墓地");
            Assert.AreEqual(deck2Before + 1, DeckCount(game, 2), "**进了其拥有者（对手）的牌库**");
            var deck2 = game.ZoneManager.GetZoneCards(CardZone.Deck, 2);
            Assert.IsTrue(ReferenceEquals(deck2[deck2.Count - 1], dead), "置于**牌库底**（列表末尾）");
            Assert.AreEqual(deck1Before - 1, DeckCount(game, 1), "**自己抓了一张牌**");
        }

        /// <summary>FAQ 行为：没牌可放回 ⇒ **不抓牌**。</summary>
        [Scenario("SCN-XQ049-ADMISSION-812F19DF9E")]
        public void TestXQ049_墓地无可放回的牌时不抓牌()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Brown, 5);
            TestGateway.Install(game, new AutoAnswerGateway());

            // 双方墓地清空（起手/初始化可能留有牌）
            foreach (int pid in new[] { 1, 2 })
                foreach (var c in new List<CardInstance>(game.ZoneManager.GetZoneCards(CardZone.Graveyard, pid)))
                    game.ZoneManager.MoveToDeckBottom(c, pid);
            Assert.AreEqual(0, GraveCount(game, 1), "前置：本方墓地空");
            Assert.AreEqual(0, GraveCount(game, 2), "前置：对手墓地空");

            var card = CardInHand(game, "XQ049_zangli", 1);
            int deck1Before = DeckCount(game, 1);

            game.PlayerActionService.PlayCard(1, card.UID, null, null);   // 没有合法目标
            ResolveStack(game);

            Assert.AreEqual(deck1Before, DeckCount(game, 1),
                "**FAQ：无法完成『置于牌库底』⇒ 无法抓一张牌**（牌库不该少）");
            Assert.AreEqual(0, GraveCount(game, 1) - (card.CurrentZone == CardZone.Graveyard ? 1 : 0),
                "墓地没有多出别的牌（只有葬礼自身可能在其中）");
        }
    }
}
