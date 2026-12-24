using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【P3·K25】「道途」唯一性（JC034 心兽之道「你只能操控至多一个道途」）。
    /// **用户 2026-09 口径**：与【领袖】**同一套处理**——场上存在多个道途时**由该玩家选择一个牺牲**。
    ///  · 规则声明：`StaticKind.UniquePathAtMostOne`（只印在 JC034 上；未印该规则的「道途」卡互不限制）；
    ///  · 消费点：`PathRule.EnforceOnEntry`（挂 `ZoneManager.OnPostMove`，覆盖结附秘社的 `AttachedZone` 落点）；
    ///  · 超限 → **立刻**由该控制者选一个牺牲：**不入堆叠、不可被响应**；牺牲＝死亡（广播死亡触发）；
    ///  · 决策三条路径：单机 `（已删除的）IGameUIHooks.PromptPickCard`（不可取消）／联机 `Kind.SelectTarget`／
    ///    无 UI 确定性兜底（优先牺牲最新进场者）。
    /// </summary>
    public class P3PathUniquenessTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 340 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, string subCategory = null,
            CardCategory category = CardCategory.Attachment)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = 1,
            };
            if (subCategory != null) tmpl.SubCategories.Add(subCategory);
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>把一张"道途"卡结附到本方秘社上（与 `EffectEngine.AttachSearchedCard` 的秘社落点同款）。</summary>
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

        private static List<CardInstance> Paths(GameInitializer game, int playerId)
            => PathRule.PathsOnField(game.CardManager, playerId);

        /// <summary>选卡窗口桩：按给定 UID 回包（构造时传入）。</summary>
        // ==================== ① 结构：JC034 声明了"至多一个道途"静止标记 ====================

        public void TestPath_JC034结构()
        {
            var tmpl = Load("JC034_xinshouzhidao");
            Assert.IsNotNull(tmpl, "JC034 模板应可加载");
            var e = FindEffect(tmpl, "JC034_A_UniquePathAtMostOne");
            Assert.IsNotNull(e, "JC034 应有『你只能操控至多一个道途』效果");
            Assert.AreEqual(EffectTiming.Static, e.Timing, "以静止规则表达");
            Assert.IsNotNull(e.StaticEffects, "有静止效果声明");
            Assert.AreEqual(StaticKind.UniquePathAtMostOne, e.StaticEffects[0].Kind, "静止种类＝道途唯一性");
            Assert.IsTrue(tmpl.SubCategories.Contains("道途"), "本卡自身是『道途』子类别");
        }

        /// <summary>
        /// 【2026-09 修复·用户实测】"JC034 现在无法正常打出结附于秘社"。
        /// 根因：JC034 的 C# 构建器**从未声明打出目标规则**（`TargetRules` 为空），而
        /// `CardManager.IsLegalPlayTarget` 逐条裁决 `TargetRules` ⇒ 空表＝**任何目标都不合法**、卡永远打不出。
        /// 本用例锁定：① 打出目标含秘社且限本方；② 本方秘社实例是合法打出目标。
        /// </summary>
        /// 【B-JC034-1】报障原话：「无法打出」。根因＝`TargetRules` 为空：`IsLegalPlayTarget` **逐条**裁决，空表 ⇒ 任何目标都不合法。
        [Scenario("SCN-JC-ADMIT-034-PATH")]
        public void TestPath_JC034可结附本方秘社()
        {
            var tmpl = Load("JC034_xinshouzhidao");
            Assert.IsTrue(tmpl.TargetRules != null && tmpl.TargetRules.Count > 0,
                "『结附于本方秘社』必须由 TargetRules 承担（空表 ⇒ 永远打出不了）");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "打出目标大类＝秘社");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "限**本方**秘社");
            Assert.IsTrue(tmpl.GetAllowedTargets().Contains(TargetKind.Council), "允许目标大类应含秘社");

            var cm = OwnFixture(new CardManager());
            cm._Ready();
            var src = new CardInstance(tmpl, "TS_path_src") { OwnerId = 1, ControllerId = 1 };
            src.CurrentZone = CardZone.Hand;
            var selfCouncil = new CardInstance(new CouncilCardData { CardName = "本方秘社" }, "TS_path_c1")
            { OwnerId = 1, ControllerId = 1 };
            selfCouncil.CurrentZone = CardZone.CouncilZone;
            var enemyCouncil = new CardInstance(new CouncilCardData { CardName = "敌方秘社" }, "TS_path_c2")
            { OwnerId = 2, ControllerId = 2 };
            enemyCouncil.CurrentZone = CardZone.CouncilZone;

            Assert.IsTrue(cm.IsLegalPlayTarget(src, selfCouncil), "本方秘社必须是合法打出目标");
            Assert.IsFalse(cm.IsLegalPlayTarget(src, enemyCouncil), "敌方秘社不得作为目标");
        }

        // ==================== ② 两张道途 → 立刻牺牲掉多余的那张（无 UI 确定性兜底） ====================

        public void TestPath_两张道途_无UI兜底牺牲最新进场()
        {
            var game = NewGame();
            TestGateway.Clear(game);   // 无 UI、无网关 → 确定性兜底
            var first = AttachToCouncil(game, Load("JC034_xinshouzhidao"), 1);   // 先：印了规则的 JC034
            Assert.AreEqual(1, Paths(game, 1).Count, "前置：场上 1 张道途");
            Assert.IsTrue(game.CardManager.GetInstance(first.UID) != null, "前置：先进场者仍在场");

            var second = AttachToCouncil(game, Probe("TS_path_second", "道途"), 1);   // 再：另一张道途
            Assert.AreEqual(1, Paths(game, 1).Count, "超限 → 立刻牺牲到只剩 1 张");
            Assert.AreEqual(CardZone.Graveyard, second.CurrentZone, "兜底优先牺牲『最新进场』的那张");
            Assert.AreEqual(CardZone.AttachedZone, first.CurrentZone, "先进场的那张留在场上");
        }

        // ==================== ③ 单机有 UI：按玩家选择牺牲 ====================

        [Scenario("SCN-JC-ADMIT-034-PATH")]
        public void TestPath_单机由玩家选择牺牲哪张()
        {
            var game = NewGame();
            var first = AttachToCouncil(game, Load("JC034_xinshouzhidao"), 1);
            // 【5-B】原 `PickStub`（（已删除的）IGameUIHooks）改接网关：道途裁决＝`Kind.SelectTarget`（强制选择），
            // `PreferUid` 让回包落在"先进场"的那张上（候选顺序由服务端给，不保证第一个就是它）。
            var gw = TestGateway.Install(game, new AutoAnswerGateway { PreferUid = first.UID });

            var second = AttachToCouncil(game, Probe("TS_path_second2", "道途"), 1);

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectTarget), "询问过一次『选择哪一个牺牲』");
            Assert.AreEqual(2, gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget)?.OptionUids?.Count ?? -1,
                "候选＝两张道途");
            Assert.IsTrue(gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget)?.ForceChoice == true,
                "规则性牺牲不可取消（ForceChoice=true）");
            Assert.AreEqual(CardZone.Graveyard, first.CurrentZone, "玩家所选的那张被牺牲");
            Assert.AreEqual(CardZone.AttachedZone, second.CurrentZone, "另一张留在场上");
            Assert.AreEqual(1, Paths(game, 1).Count, "收敛到 1 张");
        }

        // ==================== ③ 暗藏道途：不占名额；翻正后立刻计入并收敛 ====================

        /// <summary>
        /// 【2026-11-01 用户口径·与领袖/独有同源】暗藏（背面朝上）的道途**不占**"至多 1 个道途"名额：
        ///  · 它不进入候选、不挤占正面道途的位置；
        ///  · 翻正（现身/被效果揭示）后才重新计入 ⇒ `CardManager.RevealCard` 补一次 `PathRule` 收敛
        ///    （`PathRule` 的常规消费点是 `OnPostMove`，原地翻面不会触发它）。
        /// </summary>
        [Scenario("SCN-JC-ADMIT-034-PATH")]
        public void TestPath_暗藏道途不占名额_翻正后收敛()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var rule = AttachToCouncil(game, Load("JC034_xinshouzhidao"), 1);   // 正面、且印了本规则

            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var covert = game.CardManager.CreateCardInstance(Probe("TS_path_cov", "道途"), 1);
            covert.SetCovert(true);
            game.ZoneManager.MoveToArea(covert, area, 1);

            Assert.AreEqual(1, Paths(game, 1).Count, "暗藏道途不占名额（只有正面 JC034 计入）");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "暗藏道途仍在场");

            var second = AttachToCouncil(game, Probe("TS_path_second3", "道途"), 1);
            Assert.AreEqual(CardZone.Graveyard, second.CurrentZone,
                "第二张**正面**道途超限被牺牲（暗藏那张不在候选里）");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "暗藏道途不得被当成牺牲候选");

            game.CardManager.RevealCard(covert);
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone,
                "翻正后重新计入 ⇒ 与在场道途超限，立刻收敛");
            Assert.AreEqual(CardZone.AttachedZone, rule.CurrentZone, "先在场且声明规则的 JC034 保留");
        }

        // ==================== ④ 场上没有任何"印了该规则"的卡 → 不施加限制 ====================

        public void TestPath_场上无卡声明规则时两张道途互不限制()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var a = AttachToCouncil(game, Probe("TS_path_a", "道途"), 1);
            var b = AttachToCouncil(game, Probe("TS_path_b", "道途"), 1);

            Assert.AreEqual(2, Paths(game, 1).Count, "两张道途都留在场上（场上无卡声明该规则）");
            Assert.AreEqual(CardZone.AttachedZone, a.CurrentZone, "a 未被牺牲");
            Assert.AreEqual(CardZone.AttachedZone, b.CurrentZone, "b 未被牺牲");
        }

        // ==================== ⑤ 不同玩家各 1 张 → 互不影响（"同一玩家"口径） ====================

        public void TestPath_不同玩家各一张互不影响()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            AttachToCouncil(game, Load("JC034_xinshouzhidao"), 1);
            var enemy = AttachToCouncil(game, Probe("TS_path_enemy", "道途"), 2);

            Assert.AreEqual(1, Paths(game, 1).Count, "P1 仍有 1 张");
            Assert.AreEqual(1, Paths(game, 2).Count, "P2 仍有 1 张");
            Assert.AreEqual(CardZone.AttachedZone, enemy.CurrentZone, "对手的道途不受 P1 规则影响");
        }
    }
}
