using System.Collections.Generic;
using System.Reflection;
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
    /// 【JZ 批 D·2026-11-10】纹身族补全（JZ057/JZ076）＋ 结附秘社（JZ029）＋ 调查对抗旁观（JZ013）。
    ///
    /// 本批新增/首次使用：
    ///  · **谓词 `WinnerIsEnemyInSameArea`**（"**敌方**玩家赢得**本地区**的调查对抗"）；
    ///  · `GrantToHost` 的三段式授予（防御 + 两个**独立**类别 / 护卫 + 类别）。
    ///
    /// 每条用例注释里标了「负例」＝把哪个守卫改掉会让它变红。
    /// </summary>
    public class JZCardBatchDTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JZ/";

        // ==================== 夹具 ====================

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            Assert.IsNotNull(tmpl, $"{fileName}.tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            int defense = 2, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = cat,
                Strength = 1,
                Defense = defense,
            };
            foreach (var s in subs ?? System.Array.Empty<string>()) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        // ==================== ① JZ013 敌方赢本地区调查 → 抓牌 ====================

        /// <summary>
        /// JZ013 迷梦窃贼「触发：当**敌方玩家**赢得**本地区**的调查对抗时，你抓一张牌。」
        ///
        /// 四条判别点（直接打谓词，避免依赖对抗流程的随机性）：
        ///  · 敌方在本卡所在地区赢 → 满足；
        ///  · **本方**在同一地区赢 → 不满足；
        ///  · 敌方在**别的地区**赢 → 不满足；
        ///  · 没有地区上下文（非对抗路径）→ 不满足。
        ///
        /// 负例：把谓词的 `enemyWon` 去掉（只判地区）⇒ 第二条红；把 `areaHit` 去掉 ⇒ 第三条红；
        /// 把 `EffectiveControllerId` 换成 `ControllerId` 不会在本用例变红（探针控制者非 0），
        /// 故这条口径靠附属场景兜——见注释而非断言。
        /// </summary>
        [Scenario("SCN-JZ013-INVESTIGATION-DRAW")]
        public void TestJZ013_敌方赢得本地区调查才抓牌()
        {
            var game = NewGame(areas: 2);
            var a0 = game.AreaManager.GetOrderedAreaUids()[0];
            var a1 = game.AreaManager.GetOrderedAreaUids()[1];
            var thief = OnField(game, Load("JZ013_mimengqiezei"), 1, a0);

            var t = Load("JZ013_mimengqiezei");
            var e = FindEffect(t, "JZ013_1_DrawWhenEnemyWinsInvestigationHere");
            Assert.IsNotNull(e, "JZ013 应有『敌方赢得本地区调查对抗』触发");
            Assert.AreEqual(EffectTiming.OnInvestigationWon, e.Timing, "时机＝调查对抗获胜");
            Assert.AreEqual("WinnerIsEnemyInSameArea", e.Condition?.Predicate, "条件谓词（本批新增）");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[0].Verb, "动作＝抓牌");
            Assert.AreEqual("自己", e.Actions[0].Args[1], "「**你**抓一张牌」＝本卡控制者");

            var ee = game.EffectEngine;
            Assert.IsTrue(ee.EvaluateCondition("WinnerIsEnemyInSameArea", thief, null, null, 2, a0),
                "敌方在本卡所在地区赢 ⇒ 满足");
            Assert.IsFalse(ee.EvaluateCondition("WinnerIsEnemyInSameArea", thief, null, null, 1, a0),
                "**本方**在同一地区赢 ⇒ 不满足");
            Assert.IsFalse(ee.EvaluateCondition("WinnerIsEnemyInSameArea", thief, null, null, 2, a1),
                "敌方在**别的地区**赢 ⇒ 不满足");
            Assert.IsFalse(ee.EvaluateCondition("WinnerIsEnemyInSameArea", thief, null, null, 2, ""),
                "没有获胜地区（非对抗路径）⇒ 不满足");
        }

        [Scenario("SCN-JZ013-INVESTIGATION-ORIGINAL-SEAT")]
        public void TestJZ013_入栈后易主或离开本地区仍由原触发席抓牌()
        {
            foreach (var change in new[] { "夺控", "机动", "离场" })
            {
                var game = JzWmFixture.Game();
                var thief = JzWmFixture.Field(game, Load("JZ013_mimengqiezei"));
                var area = thief.ZoneDetailId;
                var draw = game.CardManager.CreateCardInstance(Probe("JZ013_draw"), 1);
                game.ZoneManager.MoveToDeckTop(draw, 1);
                int enemyHand = game.CardManager.GetHandCardsByOwner(2).Count;

                game.TurnManager.EmitPoints.OnInvestigationWon(1, area);
                game.TurnManager.EmitPoints.OnInvestigationWon(2, JzWmFixture.Area(game, 1));
                Assert.IsTrue(game.StackManager.IsEmpty, "本方赢或对手赢外地区均无条目");
                game.TurnManager.EmitPoints.OnInvestigationWon(2, area);
                BtFixture.AssertStacked(game, thief);

                switch (change)
                {
                    case "夺控": game.ZoneManager.ChangeController(thief, 2); break;
                    case "机动": game.ZoneManager.MoveToArea(thief, JzWmFixture.Area(game, 1), 1); break;
                    case "离场": game.ZoneManager.MoveToHand(thief, 1); break;
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Hand, draw.CurrentZone, change + "后仍由原触发玩家抓到牌");
                Assert.AreEqual(enemyHand, game.CardManager.GetHandCardsByOwner(2).Count, change);
            }
        }

        // ==================== ② JZ029 非资产 + 结附本方秘社 + 进场弃牌 ====================

        /// <summary>
        /// JZ029 锐齿颈环「非资产 结附于本方秘社 进场触发：目标玩家弃一张手牌。」
        /// 负例：把 `Discard` 的第三参从 `"自选"` 改成 `"随机"` ⇒ 第二条断言红（卡文没写"随机"）。
        /// </summary>
        [Scenario("SCN-JZ029-KEYWORD-NONASSET")]
        public void TestJZ029_结构()
        {
            var t = Load("JZ029_ruichijinghuan");

            var nonAsset = FindEffect(t, "JZ029_1_NonAsset");
            Assert.IsNotNull(nonAsset, "应有『非资产』");
            Assert.IsTrue(t.HasInherentKeyword("非资产"), "「非资产」是卡面固有词条");

            Assert.AreEqual(TargetKind.Council, t.TargetRules?[0].Kind, "结附目标是**秘社**");
            Assert.IsTrue(t.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "「**本方**秘社」");

            var e = FindEffect(t, "JZ029_2_EnterTargetPlayerDiscard");
            Assert.IsNotNull(e, "应有进场触发");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "「**进场**触发」");
            Assert.AreEqual(TargetKind.Player, e.Target?.Kind, "目标是**玩家**");
            Assert.AreEqual(ActionVerb.Discard, e.Actions[0].Verb, "弃牌");
            Assert.AreEqual("1", e.Actions[0].Args[0], "一张");
            Assert.AreEqual("目标玩家", e.Actions[0].Args[1], "由**该玩家**弃");
            Assert.AreEqual("自选", e.Actions[0].Args[2], "卡文无「随机」⇒ 该玩家自选");
        }

        // ==================== ③ JZ057 结附：+1防御 & 两个类别 ====================

        /// <summary>
        /// JZ057 骷髅纹身「持续：受此结附的角色获得 +1防御力，且额外具有不死生物和骷髅类别。」
        ///
        /// 判别点：三条授予**都落在宿主**（`GrantToHost`），且两个类别是**各自独立**的一条授予。
        /// 负例：把两条 `SubCategory` 合成一条 `Value="不死生物,骷髅"` ⇒ 第三条断言红
        /// （`HasSubCategory("骷髅")` 为 false，这正是"额外具有 A 和 B"的常见写错法）。
        /// </summary>
        // 授予节点的卡级证据（B4-2）：+1 防御与「不死生物」「骷髅」两条**独立**类别，落点＝宿主。
        [Scenario("SCN-JZ057-HOST-GRANT")]
        public void TestJZ057_宿主获得防御与两个类别()
        {
            var game = NewGame(areas: 2);
            var area = FirstArea(game);
            var host = OnField(game, Probe("JZ057_host", CardCategory.Character, 2, "人类"), 1, area);
            int baseDefense = host.CurrentDefense;

            var tmpl = Load("JZ057_kulouwenshen");
            var e = FindEffect(tmpl, "JZ057_1_GrantDefenseAndUndeadSkull");
            Assert.IsNotNull(e, "应有持续授予");
            Assert.IsTrue(e.GrantToHost, "授予落点＝**宿主**（不是纹身自己）");
            Assert.AreEqual(3, e.ContinuousGrants.Count, "三条授予：防御 + 两个类别");

            var tattoo = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(tattoo, host, area);

            Assert.AreEqual(baseDefense + 1, host.CurrentDefense, "宿主获得 +1 防御力");
            Assert.IsTrue(host.HasSubCategory("不死生物"), "宿主额外具有「不死生物」");
            Assert.IsTrue(host.HasSubCategory("骷髅"), "宿主额外具有「骷髅」（必须是**独立**的一条授予）");
            Assert.IsFalse(tattoo.HasSubCategory("骷髅"), "纹身自己不该获得该类别（落点必须是宿主）");
        }

        // ==================== ④ JZ076 结附：护卫1 & 罪犯 ====================

        /// <summary>
        /// JZ076 大天狗纹身「持续：受此结附的角色获得护卫1，且额外具有罪犯类别。」
        /// 负例：把 `Attribute:护卫` 写成 `Keyword:护卫` ⇒ 第一条断言红
        /// （护卫 N 的唯一判据是属性数值，见 `KeywordEffects.Guard` 与 `GuardAllocationRule`）。
        /// </summary>
        // 授予节点的卡级证据（B4-2）：`Attribute:护卫` 通道而非 `Keyword:护卫`，且「罪犯」是独立类别。
        [Scenario("SCN-JZ076-HOST-GRANT")]
        public void TestJZ076_宿主获得护卫与罪犯类别()
        {
            var game = NewGame(areas: 2);
            var area = FirstArea(game);
            var host = OnField(game, Probe("JZ076_host", CardCategory.Character, 2, "人类"), 1, area);

            var tmpl = Load("JZ076_datiangouwenshen");
            var tattoo = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(tattoo, host, area);

            Assert.AreEqual(1, host.GetAttribute("护卫"), "宿主获得护卫 1（属性通道）");
            Assert.IsTrue(host.HasSubCategory("罪犯"), "宿主额外具有「罪犯」类别");
        }
    }
}
