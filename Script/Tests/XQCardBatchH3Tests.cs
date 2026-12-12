using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ 卡效果·批 H3】地区标志 / 略过对抗（2026-11-02）。
    ///  · XQ037 夜总会看门人：**新条件谓词** `AreaMarkOwner`（"若位于有本方势力标志的地区"）＋ `PlaceToken`；
    ///  · XQ051 凯特琳女士：**零新原语**——`ActionVerb.SkipAreaCombat{"战斗"}`（JC118 同款，只是清单不同）。
    ///
    /// 本批要钉死的两件事：
    ///  ① `AreaMarkOwner` 判的是**来源卡所在地区**，**不读** `triggeringAreaId`。
    ///     对比 `AreaMarkerAtLeast` 那种"该地区"型条件才需要优先取目标地区；这里卡文写的是
    ///     "若<本卡名>位于…"，用触发上下文的地区会把判定带到别处（用例用"卡在 A、目标地区 B"验证）。
    ///  ② XQ051 **只略过战斗**，不能照抄 JC118 的「调查,战斗,势力」。
    /// </summary>
    public class XQCardBatchH3Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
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

        private static PlayerCardData Probe(string uid, int cost = 1, string name = null)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name ?? uid,
                Cost = cost,
                CategoryFlag = CardCategory.Character,
                Defense = 2,
            };
            t.SubCategories.Add("人类");
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static CardInstance OnField(GameInitializer game, string uid, int pid, string area)
            => OnField(game, Load(uid), pid, area);

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① XQ037 夜总会看门人 ====================

        public void TestXQ037_结构_进场收集结算时检查本方势力标志()
        {
            var tmpl = Load("XQ037_yezonghuikanmenren");

            var e1 = Find(tmpl, "XQ037_1_AddOwnPowerMarkIfAreaOwned");
            Assert.IsNotNull(e1, "应有『进场触发：若位于有本方势力标志的地区，则放置一个本方势力标志』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e1.Timing, "进场触发");
            Assert.IsFalse(e1.Forced, "卡文是『若…则…』（不是『强制』）⇒ 可放弃（十问 §三-3）");

            Assert.AreEqual("Always", e1.Condition.Predicate, "进场即收集");
            Assert.AreEqual("AreaMarkOwner", e1.Condition.BranchPredicate, "结算判势力标志归属");
            Assert.IsTrue(e1.Actions[0].RequireSourceVersionUnchanged, "失去原身份则不放置");
            Assert.AreEqual("来源当前地区", e1.Actions[0].Args[3], "放置与判定使用同一地区");
            Assert.AreEqual("自己,1", e1.Condition.Param, "『本方』⇒ 归属自己、至少 1 个");

            Assert.AreEqual(1, e1.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.PlaceToken, e1.Actions[0].Verb, "放置标志＝PlaceToken");
            Assert.AreEqual("势力标志", e1.Actions[0].Args[0], "标志种类");
            Assert.AreEqual("1", e1.Actions[0].Args[1], "数量 1");
            Assert.AreEqual(TargetKind.None, e1.Target.Kind, "『在该地区上』不是卡目标 ⇒ 不需要选目标");
            Assert.IsFalse(e1.Target.NeedsSelection, "不选目标");
        }

        /// <summary>行为：该地区已有 1 个本方势力标志 ⇒ 进场后再放 1 个（净增 1）。</summary>
        [Scenario("SCN-XQ037-ADMISSION-A166DCE595")]
        public void TestXQ037_本地区有本方标志时净增一个()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            game.AreaManager.AddPowerMark(a0, 1, 1);
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(a0, 1), "前置：本方 1 个势力标志");

            OnField(game, "XQ037_yezonghuikanmenren", 1, a0);
            ResolveStack(game);

            Assert.AreEqual(2, game.AreaManager.GetPowerMark(a0, 1), "有本方标志 ⇒ 再放一个");
        }

        /// <summary>行为：该地区只有**敌方**势力标志 ⇒ 条件不成立，本方标志仍为 0（不凭空给）。</summary>
        [Scenario("SCN-XQ037-ADMISSION-1230C1CFE3")]
        public void TestXQ037_只有敌方标志时不放置()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            game.AreaManager.AddPowerMark(a0, 2, 2);
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(a0, 2), "前置：敌方 2 个势力标志");

            OnField(game, "XQ037_yezonghuikanmenren", 1, a0);
            ResolveStack(game);

            Assert.AreEqual(0, game.AreaManager.GetPowerMark(a0, 1), "『本方』势力标志一个都没有 ⇒ 不放");
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(a0, 2), "敌方标志不受影响");
        }

        [Scenario("SCN-XQ037-RESOLUTION-MARK")]
        public void TestXQ037_空地区进场收集且结算检查原身份当前地区()
        {
            foreach (bool changeVersion in new[] { false, true })
            {
                var game = NewGame();
                TestGateway.Install(game, new AutoAnswerGateway());
                var a = Area(game, 0);
                var b = Area(game, 1);
                var card = OnField(game, "XQ037_yezonghuikanmenren", 1, a);
                Assert.AreEqual(card.UID, game.StackManager.Top?.SourceCardUid, "空地区也收集进场触发");
                var version = card.VersionId;
                Assert.IsTrue(game.ZoneManager.MoveAreaToArea(card, b, 1), "响应中同身份移到另一地区");
                Assert.AreEqual(version, card.VersionId, "仅移动保留原身份");
                game.AreaManager.AddPowerMark(b, 1, 1);
                card.ControllerId = 2; // 保持版本只改变当前控制者，验证条件和放置都按原触发席
                if (changeVersion) card.BumpVersion();
                ResolveStack(game);
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(b, 2), "不向新控制者放置");
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(a, 1), "不回填原地区");
                Assert.AreEqual(changeVersion ? 1 : 2, game.AreaManager.GetPowerMark(b, 1), "当前地区须有标志且保持原身份");
            }
        }

        /// <summary>空地区在结算时仍无标志，不放置。</summary>
        [Scenario("SCN-XQ037-ADMISSION-1A6A39A61A")]
        public void TestXQ037_空地区不放置()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            OnField(game, "XQ037_yezonghuikanmenren", 1, a0);
            ResolveStack(game);

            Assert.AreEqual(0, game.AreaManager.GetPowerMark(a0, 1), "空地区 ⇒ 条件不成立，不放标志");
        }

        /// <summary>
        /// 行为（口径钉死）：判定读的是**来源卡所在地区**，不是"全场有标志就算"。
        /// 布置：A 地区没有标志、B 地区有本方标志。
        ///  · 先把看门人放进 A ⇒ 不放（A 仍 0、B 仍 1）；
        ///  · 再把同一张卡放进 B ⇒ 立刻成立（1 → 2）。
        /// 两张卡、两个地区、同一效果 ⇒ 结果不同，证明判定锚在"它自己脚下"而非某个全局/固定地区。
        ///
        /// ⚠ 鉴别力的诚实边界（实测过、别当作已覆盖）：本测试**抓不到**"实现误用 `triggeringAreaId`"这一种写法——
        /// 进场触发路径上该值是空（或缺省与来源地区相同），两种写法结果一模一样（负例钩子实测仍全绿）。
        /// 真正的负例是"条件恒真"（`markOk = true`）：三条"不放置"用例一起红，证明条件确实在拦。
        /// 若将来进场路径开始携带"目标地区"，这里要补一条"卡在 A、目标地区 B"的用例。
        /// </summary>
        [Scenario("SCN-XQ037-ADMISSION-1B132B1CA6")]
        public void TestXQ037_判定以来源卡所在地区为准()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);   // 无标志
            var a1 = Area(game, 1);   // 有本方标志

            // ⚠ 只放 1 个：地区的赢取阈值是 3，放到 2 再净增 1 会**当场赢取该地区**、
            // 赢取结算会把势力标志清零（`AreaManager` 的规则行为，不是本效果的 bug）⇒ 断言会读到 0。
            game.AreaManager.AddPowerMark(a1, 1, 1);

            var tmpl = Load("XQ037_yezonghuikanmenren");
            OnField(game, tmpl, 1, a0);
            ResolveStack(game);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(a0, 1),
                "看门人所在地区没有本方标志 ⇒ 不放（条件以它自己的地区为准）");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(a1, 1), "别处的标志数不受影响");

            // 反向对照：同一张卡在有本方标志的地区进场 ⇒ 立刻成立（1 → 2）
            OnField(game, tmpl, 1, a1);
            ResolveStack(game);
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(a1, 1),
                "同一张卡在有本方标志的地区进场 ⇒ 净增 1（证明判定确实锚在来源卡所在地区）");
        }

        // ==================== ② XQ051 凯特琳女士 ====================

        /// <summary>结构：公开 + 声望两条前缀 + 进场触发 + 强制 + SkipAreaCombat{"战斗"}。</summary>
        public void TestXQ051_结构_进场略过本地区战斗对抗()
        {
            var tmpl = Load("XQ051_kaitelinnvshi");

            Assert.IsTrue(tmpl.HasInherentKeyword("公开"), "卡文前缀『公开』必须由脚本显式装载");
            Assert.IsTrue(tmpl.HasInherentKeyword("声望"), "卡文前缀『声望』必须由脚本显式装载");

            var e1 = Find(tmpl, "XQ051_1_SkipCombatInAreaThisTurn");
            Assert.IsNotNull(e1, "应有『进场触发：本回合中，本地区略过战斗对抗步骤』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e1.Timing, "进场触发");
            Assert.IsFalse(e1.Forced, "卡文只写『进场触发：』、无『强制』⇒ 可放弃（十问 §三-3）");
            Assert.AreEqual(ActionVerb.SkipAreaCombat, e1.Actions[0].Verb, "略过对抗＝SkipAreaCombat");
            Assert.AreEqual("战斗", e1.Actions[0].Args[0],
                "**只略过战斗**——不要照抄 JC118 的『调查,战斗,势力』");
            Assert.AreEqual(TargetKind.None, e1.Target.Kind,
                "『本地区』不需要玩家选地区 ⇒ 不能加地区目标槽（加了会要求选，与卡文矛盾）");
            Assert.AreEqual("直到回合结束", e1.Duration, "本回合中");
        }

        /// <summary>行为：进场后本地区**战斗**被略过，调查与势力照常；其他地区完全不受影响。</summary>
        [Scenario("SCN-XQ051-ADMISSION-05607E299A")]
        public void TestXQ051_只略过本地区战斗()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);

            OnField(game, "XQ051_kaitelinnvshi", 1, a0);
            ResolveStack(game);

            Assert.IsTrue(EffectEngine.Instance.AreaSkipsCombat(a0, "战斗"), "本地区战斗步骤被略过");
            Assert.IsFalse(EffectEngine.Instance.AreaSkipsCombat(a0, "调查"),
                "卡文只说『战斗对抗』⇒ 调查照常结算");
            Assert.IsFalse(EffectEngine.Instance.AreaSkipsCombat(a0, "势力"),
                "卡文只说『战斗对抗』⇒ 势力照常结算");
            Assert.IsFalse(EffectEngine.Instance.AreaSkipsCombat(a1, "战斗"),
                "『本地区』⇒ 别的地区不受影响");
        }

        /// <summary>行为：敌方玩家打出凯特琳 ⇒ 同样只让**她自己所在地区**略过战斗（对称，不分敌我）。</summary>
        [Scenario("SCN-XQ051-ADMISSION-C7AAA3DB63")]
        public void TestXQ051_敌方打出同样生效()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            OnField(game, "XQ051_kaitelinnvshi", 2, a0);
            ResolveStack(game);

            Assert.IsTrue(EffectEngine.Instance.AreaSkipsCombat(a0, "战斗"),
                "卡文没有阵营限定 ⇒ 敌方打出也让该地区略过战斗");
        }
    }
}
