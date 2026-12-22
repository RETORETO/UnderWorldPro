using System.Collections.Generic;
using System.Linq;
using Cards.Effects.PlayerCards.BH;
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
    /// 【BH 第四批·T-IMPL-BH-B3】覆盖已裁定 BH 7 卡（BH010/011/012/017/035/043/055）及全部新增共享引擎小原语（零 `AnswerOldest()`）：
    ///  · 威名/声望来源标记透传（`TriggerContext.PlacementSourceTag` / `EffectData.RequiredPlacementSourceTags`）与 `MoveToZone` 横置入资产区；
    ///  · `BH010 默契搭档`（BH-R01 裁定 A：独立入堆叠触发、绕过威名去重桶、不带威名来源标记防循环、跨区与双搭档叠加）；
    ///  · `BH011 窥秘灵能者`（威名来源抓 1 张、资产区【心心】光环授全部本方威名角色含自身［白眼］及动态开关）；
    ///  · `BH012 夜班员工`（BH-R02 裁定：限结附本方暗藏者、`ContinuousDirectKind.PowerCombatWon` 无堆叠直结抓 1、宿主现身/翻面/版本号更新立即脱落结束影响）；
    ///  · `BH017 觅血者` / `BH035 看护哈拉和林的乌都干`（BH-R03 裁定 A：`ActionVerb.CreateCardToGraveyard` 按 `BQ040_xianxue` / `XQ046_wumingshiti` 无上限动态创建置入发动者墓地并广播入墓；【暴露】非资产）；
    ///  · `BH043 蒂亚戈`（BH-R08 裁定 A：固有智谋、`StaticKind.CannotBeLocked` 仅拦动作不拦目标、`IconRewriteVictim.AllyCharactersOfColorOrSubCategory` 本方黑∪罪犯白眼→黑眼、快速横置弃 1 潜伏）；
    ///  · `BH055 名利场`（结附本方秘社、仅响应声望/威名来源将牌库顶正面横置置入资产区、非目标来源与空牌库边界）；
    ///  · `BH010` + `BH011` + `BH055` 三卡同场联动整链验证。
    /// </summary>
    public class BhFourthBatchTests : TestRunner
    {
        private static GameInitializer NewGame(int areas = 2)
        {
            var g = new GameInitializer { DebugSeed = 20261206 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            for (int pid = 1; pid <= 2; pid++)
            {
                for (int i = 0; i < 6; i++)
                {
                    var t = JzWmFixture.Probe($"bh4-asset-{pid}-{i}");
                    foreach (CardColor c in System.Enum.GetValues(typeof(CardColor)))
                        t.Colors.Add(c);
                    var inst = g.CardManager.CreateCardInstance(t, pid);
                    g.ZoneManager.MoveToAsset(inst, pid);
                }
            }
            g.TurnManager.FirstPlayerId = 1;
            g.PlayerManager.SetFirstPlayer(1);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static PlayerCardData LoadCard(string pack, string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            Cards.Effects.PlayerCards.BH.BHEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/{pack}/{uid}.tres");
            Assert.IsNotNull(tmpl, $"应加载玩家卡资源：{pack}/{uid}");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            Assert.IsNotNull(tmpl, "卡模板不能为空");
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            Assert.IsTrue(false, $"缺少预期效果：{effectId}");
            return null;
        }

        private static CardInstance CouncilOf(GameInitializer g, int pid)
        {
            var list = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, pid);
            Assert.IsTrue(list != null && list.Count > 0, $"玩家{pid} 应有秘社在场");
            return list[0];
        }

        private static void ClearHand(GameInitializer g, int pid)
        {
            foreach (var c in new List<CardInstance>(g.CardManager.GetHandCardsByOwner(pid)))
                g.ZoneManager.MoveToGraveyard(c, pid);
        }

        private static void ClearDeck(GameInitializer g, int pid)
        {
            foreach (var c in new List<CardInstance>(g.TurnManager.GetDeckOf(pid)))
                g.TurnManager.RemoveCardFromDeckOf(pid, c);
        }

        private static void ClearAssets(GameInitializer g, int pid)
        {
            foreach (var c in new List<CardInstance>(g.ZoneManager.GetZoneCards(CardZone.AssetZone, pid)))
                g.ZoneManager.MoveToGraveyard(c, pid);
        }

        private static void ClearGraveyard(GameInitializer g, int pid)
        {
            foreach (var c in new List<CardInstance>(g.ZoneManager.GetZoneCards(CardZone.Graveyard, pid)))
                g.ZoneManager.MoveToDeckBottom(c, pid, toTop: false);
        }

        private static CardInstance PutOnDeckTop(GameInitializer g, int pid, PlayerCardData tmpl)
        {
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static PlayerCardData CharacterProbe(string uid, string name = null, int cost = 1,
            int inv = 0, int str = 1, int pow = 0, int def = 2,
            int fsInv = 0, CardColor color = CardColor.Brown, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name ?? uid,
                Cost = cost,
                Investigation = inv,
                Strength = str,
                Power = pow,
                Defense = def,
                FirstStrikeInvestigation = fsInv,
                CategoryFlag = CardCategory.Character,
                Colors = new Array<CardColor> { color },
                _effectsInjected = true,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        // ==================== 1. BH010 默契搭档 ====================

        [Scenario("SCN-BH010-WEIMING-EXTRA-MARKS")]
        public void TestBH010_本方威名放置势力标志独立触发额外放置_绕过去重且不无限循环()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            string a1 = JzWmFixture.Area(g, 1);

            var bh010Tmpl = LoadCard("BH", "BH010_moqidadang");
            var bh007Tmpl = LoadCard("BH", "BH007_quanjishou");
            var partner1 = JzWmFixture.Field(g, bh010Tmpl, 1, 0);
            Assert.IsTrue(partner1.HasCurrentKeyword("威名"), "BH010 应具有固有威名关键词");

            // ① 自身在地区0 赢得战斗对抗 → 威名放 1 枚 → BH010 独立触发再放 1 枚（总 2 枚，无无限循环）
            g.TurnManager.EmitPoints.OnCombatWon(1, a0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.AreaManager.GetPowerMark(a0, 1),
                "BH-R01 裁定 A：威名放置 1 枚后 BH010 独立触发绕过去重桶额外放置 1 枚，合计 2 枚且不无限循环");

            // ② 跨地区场景：BH010 在地区0，另一张本方威名（BH007）在地区1 赢得战斗 → 额外 1 枚落在事件地区 a1
            JzWmFixture.Field(g, bh007Tmpl, 1, 1);
            g.TurnManager.EmitPoints.OnCombatWon(1, a1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.AreaManager.GetPowerMark(a1, 1),
                "本方在地区1 因威名放势力标志时，位于地区0 的 BH010 应在地区1 额外放 1 枚（总 2 枚）");
            Assert.AreEqual(2, g.AreaManager.GetPowerMark(a0, 1), "地区0 势力标志数不应被错误改动");

            // ③ 双 BH010 在场：单次威名放置后两张 BH010 各独立触发 1 次（+1 威名 + 2 额外 = +3，无互相循环）
            var doubleGame = NewGame(areas: 0);
            var areaData = ResourceLoader.Load<AreaCardData>("res://Cards/Data/AreaCards/DQ016_luoshanji.tres");
            Assert.IsNotNull(areaData);
            var area = doubleGame.CardManager.CreateCardInstance(areaData, 0);
            doubleGame.PlayerActionService.RegisterArea(area.UID, 1, area);
            JzWmFixture.Field(doubleGame, bh010Tmpl, 1);
            JzWmFixture.Field(doubleGame, bh010Tmpl, 1);
            doubleGame.TurnManager.EmitPoints.OnCombatWon(1, area.UID);
            JzWmFixture.Settle(doubleGame);
            Assert.AreEqual(3, doubleGame.AreaManager.GetPowerMark(area.UID, 1),
                "双 BH010 在场时单次威名应共放置 3 枚（1 威名 + 2 独立额外），不得互相触发无限循环");
        }

        [Scenario("SCN-BH010-OTHER-SOURCES-AND-ENEMY-REJECTED")]
        public void TestBH010_非威名来源与敌方威名不触发()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            var bh010Tmpl = LoadCard("BH", "BH010_moqidadang");
            JzWmFixture.Field(g, bh010Tmpl, 1, 0);

            // 普通放置（无来源标签）
            g.AreaManager.AddPowerMark(a0, 1, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(a0, 1), "无来源标签的普通放置不得触发 BH010");

            // 声望来源
            g.AreaManager.AddPowerMark(a0, 1, 1, PlacementDedupTags.Renown);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.AreaManager.GetPowerMark(a0, 1), "声望来源放置不得触发 BH010");

            // 智谋来源
            g.AreaManager.AddPowerMark(a0, 1, 1, PlacementDedupTags.ZhiMou);
            JzWmFixture.Settle(g);
            Assert.AreEqual(3, g.AreaManager.GetPowerMark(a0, 1), "智谋来源放置不得触发 BH010");

            // 敌方威名来源（仅抵扣 1 枚，不得为本方额外放置）
            g.AreaManager.AddPowerMark(a0, 2, 1, PlacementDedupTags.WeiMing);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.AreaManager.GetPowerMark(a0, 1), "敌方因威名放置势力标志不得触发本方 BH010");
        }

        // ==================== 2. BH011 窥秘灵能者 ====================

        [Scenario("SCN-BH011-WEIMING-CAUSE-DRAWS-ONCE")]
        public void TestBH011_本方威名放置势力标志抓一张牌_非威名与BH010额外放置不二次抓牌()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            var bh011Tmpl = LoadCard("BH", "BH011_kuimilingnengzhe");
            var bh010Tmpl = LoadCard("BH", "BH010_moqidadang");
            var seer = JzWmFixture.Field(g, bh011Tmpl, 1, 0);
            JzWmFixture.Field(g, bh010Tmpl, 1, 0);
            Assert.AreEqual(2, seer.CurrentDefense, "BH011 卡图左下角印刷防御为 2，进场时应为 2");
            Assert.IsTrue(seer.HasCurrentKeyword("威名"), "BH011 应具有固有威名关键词");

            ClearHand(g, 1);
            for (int i = 0; i < 4; i++)
                PutOnDeckTop(g, 1, CharacterProbe($"bh011-dk-{i}"));

            // 威名触发 + BH010 额外放置（无威名来源标签）：BH011 只应抓 1 张
            g.TurnManager.EmitPoints.OnCombatWon(1, a0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.AreaManager.GetPowerMark(a0, 1), "威名 + BH010 额外共放 2 枚");
            Assert.AreEqual(1, g.CardManager.GetHandCardsByOwner(1).Count,
                "BH011 仅因威名那 1 枚抓 1 张牌，BH010 额外放的标志不带威名来源标签，不得二次抓牌");

            // 声望 / 智谋 / 普通 / 敌方威名均不得触发抓牌
            g.AreaManager.AddPowerMark(a0, 1, 1, PlacementDedupTags.Renown);
            g.AreaManager.AddPowerMark(a0, 1, 1, PlacementDedupTags.ZhiMou);
            g.AreaManager.AddPowerMark(a0, 1, 1);
            g.AreaManager.AddPowerMark(a0, 2, 1, PlacementDedupTags.WeiMing);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.CardManager.GetHandCardsByOwner(1).Count,
                "声望/智谋/普通/敌方威名均不得触发 BH011 抓牌");
        }

        [Scenario("SCN-BH011-TWO-MIND-WEIMING-AURA")]
        public void TestBH011_资产区心心光环授予本方威名角色含自身白眼_不足两心不生效并自动撤销()
        {
            var g = NewGame(areas: 2);
            ClearAssets(g, 1);
            var bh011Tmpl = LoadCard("BH", "BH011_kuimilingnengzhe");
            var bh007Tmpl = LoadCard("BH", "BH007_quanjishou");

            var seer = JzWmFixture.Field(g, bh011Tmpl, 1, 0);
            var allyWeiMing = JzWmFixture.Field(g, bh007Tmpl, 1, 1);
            var allyNormal = JzWmFixture.Field(g, CharacterProbe("bh011-plain", fsInv: 0), 1, 0);
            var enemyWeiMing = JzWmFixture.Field(g, bh007Tmpl, 2, 0);

            // 0 点心灵：不生效
            Assert.AreEqual(0, seer.FirstStrikeInvestigationTotal, "无【心心】时 BH011 自身不得获［白眼］");
            Assert.AreEqual(0, allyWeiMing.FirstStrikeInvestigationTotal, "无【心心】时队友威名不得获［白眼］");

            // 1 点心灵：仍不生效
            var mind1 = JzWmFixture.Asset(g, 1, CardColor.Blue, MagicDomain.Mind);
            Assert.AreEqual(0, seer.FirstStrikeInvestigationTotal, "仅有 1 心时不得满足【心心】前提");
            Assert.AreEqual(0, allyWeiMing.FirstStrikeInvestigationTotal, "仅有 1 心时队友不得获［白眼］");

            // 2 点心灵（【心心】）：所有本方威名角色（含自身）获得［白眼］；非威名与敌方威名不受影响
            var mind2 = JzWmFixture.Asset(g, 1, CardColor.Blue, MagicDomain.Mind);
            Assert.AreEqual(1, seer.FirstStrikeInvestigationTotal, "满足【心心】后 BH011 自身应获 1 个［白眼］");
            Assert.IsTrue(seer.HasIcon("白眼"), "BH011 应具备图标通道［白眼］");
            Assert.AreEqual(1, allyWeiMing.FirstStrikeInvestigationTotal, "满足【心心】后跨地区本方威名角色亦应获［白眼］");
            Assert.IsTrue(allyWeiMing.HasIcon("白眼"), "队友威名应具备图标通道［白眼］");
            Assert.AreEqual(0, allyNormal.FirstStrikeInvestigationTotal, "非威名本方角色不得获得［白眼］");
            Assert.AreEqual(0, enemyWeiMing.FirstStrikeInvestigationTotal, "敌方威名角色不得获得［白眼］");

            // 移除 1 张心灵资产 → 不足【心心】立即撤销
            g.ZoneManager.MoveToGraveyard(mind2, 1);
            Assert.AreEqual(0, seer.FirstStrikeInvestigationTotal, "失去【心心】后 BH011 自身［白眼］应立即撤销");
            Assert.AreEqual(0, allyWeiMing.FirstStrikeInvestigationTotal, "失去【心心】后队友威名［白眼］应立即撤销");
            Assert.IsNotNull(mind1);
        }

        // ==================== 3. BH012 夜班员工 ====================

        [Scenario("SCN-BH012-REAL-ATTACH-AND-COHORT-DIRECT-DRAW")]
        public void TestBH012_结附目标仅限本方暗藏者_赢得所结附暗藏者参与的势力对抗无堆叠直结抓牌()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            var bh012Tmpl = LoadCard("BH", "BH012_yebanyuangong");
            Assert.AreEqual(1, bh012Tmpl.TargetRules.Count, "BH012 应有 1 条结附规则");
            var rule = bh012Tmpl.TargetRules[0];

            var att = g.CardManager.CreateCardInstance(bh012Tmpl, 1);
            var allyCovert = JzWmFixture.Field(g, CharacterProbe("bh012-cov", pow: 0), 1, 0);
            allyCovert.SetCovert(true);
            var allyFaceUp = JzWmFixture.Field(g, CharacterProbe("bh012-face", pow: 0), 1, 0);
            var enemyCovert = JzWmFixture.Field(g, CharacterProbe("bh012-ecov", pow: 0), 2, 0);
            enemyCovert.SetCovert(true);

            // 目标规则门禁校验
            Assert.IsTrue(TargetValidity.Check(att, allyCovert, rule, pm: g.PlayerManager).valid, "应允许结附于本方暗藏者");
            Assert.IsFalse(TargetValidity.Check(att, allyFaceUp, rule, pm: g.PlayerManager).valid, "不得结附于本方正面角色");
            Assert.IsFalse(TargetValidity.Check(att, enemyCovert, rule, pm: g.PlayerManager).valid, "不得结附于敌方暗藏者");

            // 结附于本方暗藏者，压制敌方暗藏者（使其横置）确保 P1 以 1:0 赢得地区0 势力对抗
            enemyCovert.SetTapped(true);
            g.ZoneManager.MoveToHand(att, 1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, att.UID, targetCardUid: allyFaceUp.UID));
            Assert.IsFalse(g.TurnManager.PlayCard(1, att.UID, targetCardUid: enemyCovert.UID));
            Assert.IsTrue(g.TurnManager.PlayCard(1, att.UID, targetCardUid: allyCovert.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(allyCovert, att.AttachedTo);
            ClearHand(g, 1);
            PutOnDeckTop(g, 1, CharacterProbe("bh012-draw1"));
            PutOnDeckTop(g, 1, CharacterProbe("bh012-draw2"));

            bool completed = false;
            g.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Power, a0, 1, () => completed = true);
            Assert.IsTrue(completed, "单机势力对抗回调应完成");
            Assert.IsTrue(g.StackManager.IsEmpty, "BH-R02 裁定：BH012 为引擎级无堆叠直结，不得向堆叠压入条目");
            Assert.AreEqual(1, g.CardManager.GetHandCardsByOwner(1).Count, "赢得所结附暗藏者参与的势力对抗应直接抓 1 张牌");

            // 网络化/异步路径同样直结抓 1 张
            g.CombatManager.ResolveAreaCombatAsync(CombatManager.CombatType.Power, a0, 1).GetAwaiter().GetResult();
            Assert.IsTrue(g.StackManager.IsEmpty, "异步路径同样为无堆叠直结");
            Assert.AreEqual(2, g.CardManager.GetHandCardsByOwner(1).Count, "异步势力对抗获胜应再直结抓 1 张牌");
        }

        [Scenario("SCN-BH012-DIRECT-DRAW-PARTICIPATION-BOUNDARIES")]
        public void TestBH012_暗藏者横置或异区或敌方获胜不抓牌()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            string a1 = JzWmFixture.Area(g, 1);
            var bh012Tmpl = LoadCard("BH", "BH012_yebanyuangong");

            var att = g.CardManager.CreateCardInstance(bh012Tmpl, 1);
            var allyCovert = JzWmFixture.Field(g, CharacterProbe("bh012-neg-cov", pow: 0), 1, 0);
            allyCovert.SetCovert(true);
            g.ZoneManager.AttachAndRegister(att, allyCovert);

            ClearHand(g, 1);
            for (int i = 0; i < 4; i++) PutOnDeckTop(g, 1, CharacterProbe($"bh012-neg-dk-{i}"));

            // ① 宿主暗藏者已横置（由同区另一本方角色赢下势力对抗）→ 暗藏者未参与，不抓牌
            var allyHelper = JzWmFixture.Field(g, CharacterProbe("bh012-helper", pow: 2), 1, 0);
            allyCovert.SetTapped(true);
            g.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Power, a0, 1, null);
            Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "横置暗藏者未参与势力对抗，BH012 不得抓牌");

            // ② 异区获胜：重置暗藏者（仍在地区0），本方在地区1 赢下势力对抗 → 不抓牌
            allyCovert.SetTapped(false);
            JzWmFixture.Field(g, CharacterProbe("bh012-a1-win", pow: 2), 1, 1);
            g.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Power, a1, 2, null);
            Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "其他地区的势力对抗获胜不得触发地区0 上的 BH012");

            // ③ 敌方赢下地区0 势力对抗 → 不抓牌
            g.ZoneManager.MoveToGraveyard(allyHelper, 1);
            JzWmFixture.Field(g, CharacterProbe("bh012-enemy-big", pow: 4), 2, 0);
            g.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Power, a0, 1, null);
            Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "敌方赢得势力对抗时本方 BH012 不得抓牌");
        }

        public void TestBH012_宿主翻面现身或SetCovertFalse版本号更新后立即脱落进墓地且影响结束()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            var bh012Tmpl = LoadCard("BH", "BH012_yebanyuangong");

            // 路径 A：经 CardManager.RevealCard 翻面现身
            var hostA = JzWmFixture.Field(g, CharacterProbe("bh012-hostA", pow: 2), 1, 0);
            hostA.SetCovert(true);
            var attA = g.CardManager.CreateCardInstance(bh012Tmpl, 1);
            g.ZoneManager.AttachAndRegister(attA, hostA);
            Assert.AreEqual(CardZone.AttachedZone, attA.CurrentZone);

            int verBeforeA = hostA.VersionId;
            Assert.IsTrue(g.CardManager.RevealCard(hostA), "宿主应正常现身");
            Assert.IsTrue(hostA.VersionId > verBeforeA, "现身应更新宿主版本号");
            Assert.AreEqual(CardZone.Graveyard, attA.CurrentZone, "宿主经 RevealCard 现身后 BH012 必须立即脱落进入墓地");
            Assert.IsNull(attA.AttachedTo, "脱落后 AttachedTo 必须清空");
            Assert.AreEqual(0, hostA.AttachedCards.Count, "宿主 AttachedCards 必须清空");

            ClearHand(g, 1);
            PutOnDeckTop(g, 1, CharacterProbe("bh012-afterA"));
            g.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Power, a0, 1, null);
            Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "脱落进墓地后赢得势力对抗不得再抓牌");

            // 路径 B：直接调用 host.SetCovert(false)（翻正触发 CovertChanged + 版本号更新）
            var hostB = JzWmFixture.Field(g, CharacterProbe("bh012-hostB", pow: 2), 1, 0);
            hostB.SetCovert(true);
            var attB = g.CardManager.CreateCardInstance(bh012Tmpl, 1);
            g.ZoneManager.AttachAndRegister(attB, hostB);

            int verBeforeB = hostB.VersionId;
            hostB.SetCovert(false);
            Assert.IsTrue(hostB.VersionId > verBeforeB, "SetCovert(false) 应更新宿主版本号");
            Assert.AreEqual(CardZone.Graveyard, attB.CurrentZone, "SetCovert(false) 翻正/版本号更新后 BH012 必须立即脱落进入墓地");
            Assert.IsNull(attB.AttachedTo, "脱落后 AttachedTo 必须清空");

            g.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Power, a0, 1, null);
            Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "SetCovert(false) 脱落后影响必须立即结束");
        }

        // ==================== 4. BH017 觅血者 ====================

        [Scenario("SCN-BH017-REVEAL-ADDS-TWO-REAL-BLOOD-CARDS")]
        public void TestBH017_觅血者现身触发从游戏外置入两张鲜血至本方墓地_无上限且广播入墓()
        {
            var g = NewGame(areas: 2);
            var bh017Tmpl = LoadCard("BH", "BH017_mixuezhe");
            Assert.AreEqual(2, bh017Tmpl.SecretValue, "BH017 隐秘应为 +2");

            // 挂一张本方入墓监听探针（非从牌库入墓，验证正常 OnEnterGraveyard 广播）
            int enterGraveTriggers = 0;
            var listenerTmpl = CharacterProbe("bh017-grave-listener");
            listenerTmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "BH017_Test_ListenBloodGrave",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.AreaZone,
                Forced = true,
                EventCardFilter = "名称:鲜血",
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "黑刀", "1", "自身" } } },
                Duration = "直到回合结束",
            });
            var listener = JzWmFixture.Field(g, listenerTmpl, 1, 0);

            ClearGraveyard(g, 1);
            var seeker = JzWmFixture.Field(g, bh017Tmpl, 1, 0);
            seeker.SetCovert(true);

            // 首次现身：从游戏外创建 2 张「鲜血」置入 P1 墓地
            Assert.IsTrue(g.CardManager.RevealCard(seeker), "BH017 应正常现身");
            JzWmFixture.Settle(g);

            var bloods = g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1)
                .Where(c => c.EffectiveCardName == "鲜血").ToList();
            Assert.AreEqual(2, bloods.Count, "首次现身应从游戏外将 2 张「鲜血」置于本方墓地");
            foreach (var b in bloods)
            {
                Assert.AreEqual(BH017_mixuezhe_Effects.BloodCardTemplateUid, b.PlayerTemplate?.UID, "模板 UID 必须为 BQ040_xianxue");
                Assert.AreEqual(1, b.OwnerId, "游戏外取得卡牌拥有者必须为发动者");
                Assert.IsTrue((b.PlayerTemplate.CategoryFlag & CardCategory.Token) == 0, "鲜血应为真实玩家卡而非指示物");
                Assert.IsTrue(b.PlayerTemplate.TargetRules.Count > 0, "动态创建的鲜血必须已完成效果注入");
            }
            Assert.AreNotEqual(bloods[0].UID, bloods[1].UID, "两张鲜血必须为各自独立实例");
            enterGraveTriggers = listener.GetAttribute("战斗");
            Assert.AreEqual(2, enterGraveTriggers, "2 张鲜血置墓应经正常墓地通道各广播一次 OnEnterGraveyard");

            // 二次潜伏再现身（BH-R03 裁定 A：无上限）→ 再增 2 张，共 4 张
            seeker.SetCovert(true);
            Assert.IsTrue(g.CardManager.RevealCard(seeker), "BH017 二次现身应成功");
            JzWmFixture.Settle(g);
            var bloodsAfter2 = g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1)
                .Where(c => c.EffectiveCardName == "鲜血").ToList();
            Assert.AreEqual(4, bloodsAfter2.Count, "BH-R03 裁定 A：游戏外具名取牌无上限，二次现身应累计 4 张鲜血");
        }

        // ==================== 5. BH035 看护哈拉和林的乌都干 ====================

        [Scenario("SCN-BH035-EXPOSED-ASSET-DENIAL")]
        public void TestBH035_暴露非资产随秘社暴露标志实时开关()
        {
            var g = NewGame(areas: 2);
            var councilP1 = CouncilOf(g, 1);
            var bh035Tmpl = LoadCard("BH", "BH035_kanhuhalahelindewudougan");

            // 无【暴露】：可正常建立资产
            var c1 = g.CardManager.CreateCardInstance(bh035Tmpl, 1);
            g.ZoneManager.MoveToHand(c1, 1);
            Assert.IsFalse(c1.HasCurrentKeyword("非资产"), "无【暴露】标志时不应具有非资产");
            Assert.IsTrue(g.TurnManager.EstablishAsset(1, c1.UID), "无【暴露】标志时应允许建立资产");
            Assert.AreEqual(CardZone.AssetZone, c1.CurrentZone);

            // 挂上【暴露】：禁止建立资产
            CouncilMarks.Add(councilP1, g.CardManager, CouncilMarks.Exposed, 1);
            var c2 = g.CardManager.CreateCardInstance(bh035Tmpl, 1);
            g.ZoneManager.MoveToHand(c2, 1);
            Assert.IsTrue(c2.HasCurrentKeyword("非资产"), "秘社有【暴露】时应具有非资产");
            Assert.IsFalse(g.TurnManager.EstablishAsset(1, c2.UID), "秘社有【暴露】时必须拦截建立资产");
            Assert.AreEqual(CardZone.Hand, c2.CurrentZone);

            // 移除【暴露】：恢复建立资产（需重置本回合建立资产次数限制：换回合或另测 HasCurrentKeyword）
            CouncilMarks.Remove(councilP1, g.CardManager, CouncilMarks.Exposed, 1);
            Assert.IsFalse(c2.HasCurrentKeyword("非资产"), "移除【暴露】后非资产应立即解除");
        }

        [Scenario("SCN-BH035-REVEAL-NAMELESS-CORPSE")]
        public void TestBH035_乌都干现身触发置入无名尸体至本方墓地_普通正面进场不触发()
        {
            var g = NewGame(areas: 2);
            var bh035Tmpl = LoadCard("BH", "BH035_kanhuhalahelindewudougan");

            // 入墓监听探针（精确匹配「无名尸体」）
            var listenerTmpl = CharacterProbe("bh035-corpse-listener");
            listenerTmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "BH035_Test_ListenCorpseGrave",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.AreaZone,
                Forced = true,
                EventCardFilter = "名称:无名尸体",
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "黑刀", "1", "自身" } } },
                Duration = "直到回合结束",
            });
            var listener = JzWmFixture.Field(g, listenerTmpl, 1, 0);

            ClearGraveyard(g, 1);

            // ① 普通正面进场（非现身）：不得触发现身触发
            var udagan = JzWmFixture.Field(g, bh035Tmpl, 1, 0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count(c => c.EffectiveCardName == "无名尸体"),
                "普通正面进场不得触发 BH035 现身触发");

            // ② 潜伏后现身：从游戏外置入 1 张「无名尸体」（XQ046_wumingshiti）至本方墓地并广播入墓
            udagan.SetCovert(true);
            Assert.IsTrue(g.CardManager.RevealCard(udagan), "BH035 应正常现身");
            JzWmFixture.Settle(g);

            var corpses = g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1)
                .Where(c => c.EffectiveCardName == "无名尸体").ToList();
            Assert.AreEqual(1, corpses.Count, "现身触发应置入 1 张「无名尸体」至本方墓地");
            Assert.AreEqual(BH035_kanhuhalahelindewudougan_Effects.NamelessCorpseTemplateUid, corpses[0].PlayerTemplate?.UID,
                "模板 UID 必须为 XQ046_wumingshiti");
            Assert.AreEqual(1, corpses[0].OwnerId, "无名尸体拥有者必须为发动者");
            Assert.AreEqual(1, listener.GetAttribute("战斗"), "无名尸体置墓应正常广播 OnEnterGraveyard");
        }

        // ==================== 6. BH043 蒂亚戈 ====================

        [Scenario("SCN-BH043-WIT-AND-LOCK-TOKEN-IMMUNITY")]
        public void TestBH043_固有智谋单触发与不能被锁定仅拦放标志不拦成为目标()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            var bh043Tmpl = LoadCard("BH", "BH043_diyage");
            var bh034Tmpl = LoadCard("BH", "BH034_siweitongbuyi");

            var tiago = JzWmFixture.Field(g, bh043Tmpl, 1, 0);
            Assert.IsTrue(tiago.HasCurrentKeyword("智谋"), "BH043 应具有固有智谋关键词");
            Assert.IsTrue(tiago.HasStaticFlag(StaticKind.CannotBeLocked), "BH043 正面在场应置位 CannotBeLocked");

            // ① 固有智谋单触发（放 1 枚不双触）
            g.TurnManager.EmitPoints.OnInvestigationWon(1, a0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(a0, 1), "BH043 固有智谋单次调查获胜应只放 1 枚势力标志");

            // ② 不能被锁定（两种别名均拦截），但其他标志（时间标志）照常放置
            g.CardManager.AddCounter(tiago, "锁定标志", 1);
            g.CardManager.AddCounter(tiago, "锁定标记", 1);
            Assert.AreEqual(0, tiago.Counters.GetValueOrDefault("锁定标志", 0), "「锁定标志」必须被 CannotBeLocked 拦截");
            Assert.AreEqual(0, tiago.Counters.GetValueOrDefault("锁定标记", 0), "「锁定标记」别名必须被 CannotBeLocked 拦截");

            g.CardManager.AddCounter(tiago, "时间标志", 2);
            Assert.AreEqual(2, tiago.Counters.GetValueOrDefault("时间标志", 0), "非锁定标志（如时间标志）不得被 CannotBeLocked 拦截");

            // ③ BH-R08 裁定 A：仍可成为 BH034 思维同步仪（放锁定标志并抓 1 张）的目标，放标志被拦、独立抓牌照常结算
            var bh034 = g.CardManager.CreateCardInstance(bh034Tmpl, 2);
            Assert.IsTrue(TargetValidity.Check(bh034, tiago, bh034Tmpl.TargetRules[0], pm: g.PlayerManager).valid,
                "BH-R08 裁定 A：不能被锁定不得阻止成为放置锁定标志卡牌的目标");
            ClearHand(g, 2);
            PutOnDeckTop(g, 2, CharacterProbe("bh043-p2-draw"));
            g.ZoneManager.AttachAndRegister(bh034, tiago);
            var modeEff = FindEffect(bh034Tmpl, "BH034_2_EnterLockDrawOrStealHost");
            g.EffectEngine.ResolveEffect(modeEff, bh034, tiago, a0, -1, -1, -1, null, 0);
            Assert.AreEqual(0, tiago.Counters.GetValueOrDefault("锁定标志", 0), "BH034 模式1 的放锁定标志应被蒂亚戈拦截");
            Assert.AreEqual(1, g.CardManager.GetHandCardsByOwner(2).Count, "BH034 模式1 的独立抓牌副效果仍应正常结算");

            // ④ 潜伏为暗藏者后静止能力失效 → 可被放置锁定标志
            tiago.SetCovert(true);
            Assert.IsFalse(tiago.HasStaticFlag(StaticKind.CannotBeLocked), "暗藏状态下静止效果应注销");
            g.CardManager.AddCounter(tiago, "锁定标志", 1);
            Assert.AreEqual(1, tiago.Counters.GetValueOrDefault("锁定标志", 0), "暗藏状态下的蒂亚戈可被放置锁定标志");
        }

        [Scenario("SCN-BH043-SECRET-REWRITES-FRIENDLY-WHITE-EYES")]
        public void TestBH043_秘社隐秘持续将本方黑或罪犯白眼替换为黑眼_并集覆盖与失隐秘还原()
        {
            var g = NewGame(areas: 2);
            var councilP1 = CouncilOf(g, 1);
            var bh043Tmpl = LoadCard("BH", "BH043_diyage");

            // 场上配置：蒂亚戈（黑+罪犯，3白眼）、纯黑非罪犯（2白眼）、非黑罪犯（1白眼）、非黑非罪犯（2白眼）、敌方黑罪犯（2白眼）
            var tiago = JzWmFixture.Field(g, bh043Tmpl, 1, 0);
            var allyBlackOnly = JzWmFixture.Field(g, CharacterProbe("bh043-blk", fsInv: 2, color: CardColor.Black, subs: new[] { "人类" }), 1, 0);
            var allyCrimOnly = JzWmFixture.Field(g, CharacterProbe("bh043-crim", fsInv: 1, color: CardColor.Red, subs: new[] { "罪犯" }), 1, 1);
            var allyOther = JzWmFixture.Field(g, CharacterProbe("bh043-other", fsInv: 2, color: CardColor.Blue, subs: new[] { "人类" }), 1, 0);
            var enemyBlackCrim = JzWmFixture.Field(g, CharacterProbe("bh043-enemy", fsInv: 2, color: CardColor.Black, subs: new[] { "罪犯" }), 2, 0);

            // 无【隐秘】：全部维持原有［白眼］
            Assert.AreEqual(3, tiago.FirstStrikeInvestigationTotal, "无【隐秘】时蒂亚戈保留 3 个［白眼］");
            Assert.AreEqual(0, tiago.CurrentInvestigation, "无【隐秘】时蒂亚戈无［黑眼］");
            Assert.AreEqual(2, allyBlackOnly.FirstStrikeInvestigationTotal);
            Assert.AreEqual(1, allyCrimOnly.FirstStrikeInvestigationTotal);

            // 挂上【隐秘】：本方黑 ∪ 罪犯（含自身）全部将［白眼］替换为［黑眼］；非黑非罪犯与敌方不受影响
            CouncilMarks.Add(councilP1, g.CardManager, CouncilMarks.Secret, 1);
            Assert.AreEqual(0, tiago.FirstStrikeInvestigationTotal, "有【隐秘】时蒂亚戈［白眼］应归零");
            Assert.AreEqual(3, tiago.CurrentInvestigation, "有【隐秘】时蒂亚戈 3 个［白眼］应转为 3 个［黑眼］");
            Assert.AreEqual(0, allyBlackOnly.FirstStrikeInvestigationTotal, "纯【黑】本方角色［白眼］应被替换");
            Assert.AreEqual(2, allyBlackOnly.CurrentInvestigation, "纯【黑】本方角色应得 2 个［黑眼］");
            Assert.AreEqual(0, allyCrimOnly.FirstStrikeInvestigationTotal, "非黑罪犯本方角色［白眼］应被替换（并集）");
            Assert.AreEqual(1, allyCrimOnly.CurrentInvestigation, "非黑罪犯本方角色应得 1 个［黑眼］");
            Assert.AreEqual(2, allyOther.FirstStrikeInvestigationTotal, "非黑非罪犯本方角色不得受影响");
            Assert.AreEqual(0, allyOther.CurrentInvestigation);
            Assert.AreEqual(2, enemyBlackCrim.FirstStrikeInvestigationTotal, "敌方黑/罪犯角色不得受影响");
            Assert.AreEqual(0, enemyBlackCrim.CurrentInvestigation);

            // 移除【隐秘】：精确还原
            CouncilMarks.Remove(councilP1, g.CardManager, CouncilMarks.Secret, 1);
            Assert.AreEqual(3, tiago.FirstStrikeInvestigationTotal, "失去【隐秘】后蒂亚戈应精确还原为 3 个［白眼］");
            Assert.AreEqual(0, tiago.CurrentInvestigation);
            Assert.AreEqual(2, allyBlackOnly.FirstStrikeInvestigationTotal, "失去【隐秘】后纯黑角色应还原");
            Assert.AreEqual(0, allyBlackOnly.CurrentInvestigation);
            Assert.AreEqual(1, allyCrimOnly.FirstStrikeInvestigationTotal, "失去【隐秘】后罪犯角色应还原");
            Assert.AreEqual(0, allyCrimOnly.CurrentInvestigation);
        }

        [Scenario("SCN-BH043-PAID-TAP-DISCARD-LATENT")]
        public void TestBH043_快速行动横置弃一张牌潜伏_已横置或空手牌不可发动()
        {
            var g = NewGame(areas: 2);
            var bh043Tmpl = LoadCard("BH", "BH043_diyage");
            var actEff = FindEffect(bh043Tmpl, "BH043_3_QuickTapDiscardLatent");
            var tiago = JzWmFixture.Field(g, bh043Tmpl, 1, 0);

            // ① 反例：0 手牌不可发动
            ClearHand(g, 1);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(tiago, actEff, null), "空手牌时不能发动 BH043 弃牌潜伏能力");
            Assert.IsFalse(tiago.IsTapped, "发动失败时不得横置自身");

            // ② 反例：已横置不可发动（即使有手牌）
            var fodder = g.CardManager.CreateCardInstance(CharacterProbe("bh043-fodder"), 1);
            g.ZoneManager.MoveToHand(fodder, 1);
            tiago.SetTapped(true);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(tiago, actEff, null), "已横置时不能发动 BH043 横置弃牌潜伏能力");
            Assert.AreEqual(CardZone.Hand, fodder.CurrentZone, "发动失败时不得弃牌");

            // ③ 正例：未横置 + 有手牌 → 横置自身 + 弃 1 张牌，结算后潜伏且保留横置
            tiago.SetTapped(false);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(tiago, actEff, null), "满足条件时快速行动应成功入堆叠");
            Assert.IsTrue(tiago.IsTapped, "支付代价后蒂亚戈应立即横置");
            Assert.AreEqual(CardZone.Graveyard, fodder.CurrentZone, "支付代价后手牌应弃置进墓地");

            JzWmFixture.Settle(g);
            Assert.IsTrue(tiago.IsCovert, "结算后蒂亚戈应潜伏为暗藏者");
            Assert.IsTrue(tiago.IsTapped, "潜伏翻面应保留横置状态");
        }

        [Scenario("SCN-BH043-STALE-SOURCE-CANNOT-GO-COVERT")]
        public void TestBH043_快速能力结算时只潜伏发动时的版本()
        {
            var g = NewGame(areas: 2);
            var template = LoadCard("BH", "BH043_diyage");
            var ability = FindEffect(template, "BH043_3_QuickTapDiscardLatent");
            var tiago = JzWmFixture.Field(g, template);
            ClearHand(g, 1);
            var discard = g.CardManager.CreateCardInstance(CharacterProbe("bh043-discard"), 1);
            g.ZoneManager.MoveToHand(discard, 1);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(tiago, ability, null));
            Assert.IsTrue(tiago.IsTapped);
            Assert.AreEqual(CardZone.Graveyard, discard.CurrentZone);
            var entry = g.StackManager.Top;
            Assert.AreEqual(ability.EffectId, entry?.EffectDataEffect?.EffectId);
            Assert.AreEqual(tiago.VersionId, entry.SourceVersionId);

            string area = tiago.ZoneDetailId;
            g.ZoneManager.MoveToHand(tiago, 1);
            Assert.IsTrue(g.CardManager.MoveCardToArea(tiago, area));
            Assert.IsTrue(tiago.VersionId > entry.SourceVersionId);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AreaZone, tiago.CurrentZone);
            Assert.IsFalse(tiago.IsCovert);
            Assert.AreEqual(CardZone.Graveyard, discard.CurrentZone);
        }

        // ==================== 7. BH055 名利场 ====================

        [Scenario("SCN-BH055-REAL-ATTACH-RENOWN-AND-WEIMING-ASSETS")]
        public void TestBH055_结附本方秘社_声望与威名均触发牌库顶正面横置置入资产区()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            var bh055Tmpl = LoadCard("BH", "BH055_minglichang");
            var bh007Tmpl = LoadCard("BH", "BH007_quanjishou");
            var bh042Tmpl = LoadCard("BH", "BH042_weilianfufu");

            var councilP1 = CouncilOf(g, 1);
            var councilP2 = CouncilOf(g, 2);
            var vanity = g.CardManager.CreateCardInstance(bh055Tmpl, 1);
            var rule = bh055Tmpl.TargetRules[0];

            // 目标规则仅允许本方秘社
            Assert.IsTrue(TargetValidity.Check(vanity, councilP1, rule, pm: g.PlayerManager).valid, "名利场应允许结附于本方秘社");
            Assert.IsFalse(TargetValidity.Check(vanity, councilP2, rule, pm: g.PlayerManager).valid, "名利场不得结附于敌方秘社");

            g.ZoneManager.MoveToHand(vanity, 1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, vanity.UID, targetCardUid: councilP2.UID));
            Assert.IsTrue(g.TurnManager.PlayCard(1, vanity.UID, targetCardUid: councilP1.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(councilP1, vanity.AttachedTo);
            ClearAssets(g, 1);
            ClearDeck(g, 1);

            var top2 = PutOnDeckTop(g, 1, CharacterProbe("bh055-top2"));
            var top1 = PutOnDeckTop(g, 1, CharacterProbe("bh055-top1"));

            // ① 威名放置势力标志 → 牌库顶 top1 正面横置置入 P1 资产区
            JzWmFixture.Field(g, bh007Tmpl, 1, 0);
            g.TurnManager.EmitPoints.OnCombatWon(1, a0);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AssetZone, top1.CurrentZone, "威名放势力标志后牌库顶应置入资产区");
            Assert.AreEqual(1, top1.ControllerId, "资产归属应为本方");
            Assert.IsFalse(top1.IsCovert, "置入资产区应为正面朝上");
            Assert.IsTrue(top1.IsTapped, "名利场置入资产区的牌必须处于横置状态");

            // ② 声望放置势力标志 → 牌库顶 top2 正面横置置入 P1 资产区
            JzWmFixture.Field(g, bh042Tmpl, 1, 0);
            g.TurnManager.EmitPoints.PowerCombatEnded(a0);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AssetZone, top2.CurrentZone, "声望放势力标志后下一张牌库顶亦应置入资产区");
            Assert.IsFalse(top2.IsCovert, "声望触发置入的资产应为正面朝上");
            Assert.IsTrue(top2.IsTapped, "声望触发置入的资产必须处于横置状态");
        }

        public void TestBH055_智谋普通放置敌方放置BH010额外放置与空牌库边界()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            var bh055Tmpl = LoadCard("BH", "BH055_minglichang");
            var councilP1 = CouncilOf(g, 1);

            var vanity = g.CardManager.CreateCardInstance(bh055Tmpl, 1);
            g.ZoneManager.AttachAndRegister(vanity, councilP1);
            ClearAssets(g, 1);
            ClearDeck(g, 1);
            var top = PutOnDeckTop(g, 1, CharacterProbe("bh055-guard"));

            // 智谋 / 普通 / 敌方威名 / 敌方声望均不得触发名利场
            g.AreaManager.AddPowerMark(a0, 1, 1, PlacementDedupTags.ZhiMou);
            g.AreaManager.AddPowerMark(a0, 1, 1);
            g.AreaManager.AddPowerMark(a0, 2, 1, PlacementDedupTags.WeiMing);
            g.AreaManager.AddPowerMark(a0, 2, 1, PlacementDedupTags.Renown);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Deck, top.CurrentZone, "智谋/普通/敌方威名/敌方声望均不得触发名利场");
            Assert.AreEqual(0, g.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count);

            // 空牌库边界：移除牌库顶后触发本方威名 → 安全无事发生
            ClearDeck(g, 1);
            g.AreaManager.AddPowerMark(a0, 1, 1, PlacementDedupTags.WeiMing);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, g.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count, "空牌库时名利场触发应安全跳过");
        }

        // ==================== 8. 三卡同场整链联动 ====================

        public void TestBH010_011_055_同场一次威名三卡各精准触发一次且无二次级联()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            var bh010Tmpl = LoadCard("BH", "BH010_moqidadang");
            var bh011Tmpl = LoadCard("BH", "BH011_kuimilingnengzhe");
            var bh055Tmpl = LoadCard("BH", "BH055_minglichang");

            JzWmFixture.Field(g, bh010Tmpl, 1, 0);
            JzWmFixture.Field(g, bh011Tmpl, 1, 0);
            var vanity = g.CardManager.CreateCardInstance(bh055Tmpl, 1);
            g.ZoneManager.AttachAndRegister(vanity, CouncilOf(g, 1));

            ClearHand(g, 1);
            ClearAssets(g, 1);
            ClearDeck(g, 1);
            for (int i = 0; i < 4; i++)
                PutOnDeckTop(g, 1, CharacterProbe($"bh-chain-dk-{i}"));

            // 单次战斗获胜 → 威名只放 1 枚（威名去重桶）→ 同步触发 BH010(+1标志无标签)、BH011(+1抓牌)、BH055(+1横置资产)
            g.TurnManager.EmitPoints.OnCombatWon(1, a0);
            JzWmFixture.Settle(g);

            Assert.AreEqual(2, g.AreaManager.GetPowerMark(a0, 1), "威名 1 枚 + BH010 额外 1 枚 = 2 枚");
            Assert.AreEqual(1, g.CardManager.GetHandCardsByOwner(1).Count, "BH011 应仅抓 1 张（不受 BH010 额外标志二次触发）");
            var assets = g.ZoneManager.GetZoneCards(CardZone.AssetZone, 1);
            Assert.AreEqual(1, assets.Count, "BH055 应仅置入 1 张资产（不受 BH010 额外标志二次触发）");
            Assert.IsTrue(assets[0].IsTapped && !assets[0].IsCovert, "BH055 置入的资产应为正面横置");
        }
    }
}
