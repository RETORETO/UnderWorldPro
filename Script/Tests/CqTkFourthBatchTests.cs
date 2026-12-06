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
    /// 【后续卡包·2026-11-16 第四批】CQ009 / CQ027 / CQ032 / CQ036。
    ///
    /// 本批的共同点：都能在**已有通道**上推进一段（`NP45` 落地后的一次性展示加成筛选、
    /// 关键词工厂、`OnCardPlayed`/`OnSecretDuelWon` 门禁、`CannotMoveWhileUnattached`），
    /// 剩余部分各有明确缺口（`NP47`／`NP48`／`NP49`／`NP50`／`NP51`／`NP52`，见各卡注释）。
    ///
    /// 覆盖纪律：结构断言（声明形态／参数逐字）＋ 行为断言（关键词真生效、不能移动真拦、传闻真授予）。
    /// 反向验证按需在用例注释里写明位置。
    /// </summary>
    public class CqTkFourthBatchTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261118 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static PlayerCardData Load(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId = 1, string area = null)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area ?? Areas(game)[0], playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        // ==================== ① CQ009 现身对抗 +3（展示牌限三类） ====================

        /// <summary>
        /// 顺序（先挂加成、再对抗）＋ 筛选串逐字（逗号＝任一中选）＋ 时机＝现身触发。
        /// 反向验证：把 `Args` 里的筛选删掉（只留 `"3"`）⇒ 第二条会红（退化成"不分牌一律+3"）。
        /// </summary>
        public void TestCq009_现身对抗加成结构()
        {
            var tmpl = Load("CQ009_yiliannafulangsuowa");
            Assert.AreEqual(2, tmpl.EffectDataList.Count, "①现身对抗 ＋ ②结束步骤（NP47 已落地）");

            var e = Find(tmpl, "CQ009_1_SecretDuelWithBonus3ForThreeSubs");
            Assert.IsNotNull(e, "应有现身触发");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing, "时机＝现身触发");
            Assert.AreEqual(2, e.Actions.Count, "两条动作：挂加成 → 打对抗");
            Assert.AreEqual(ActionVerb.NextSecretDuelBonus, e.Actions[0].Verb, "先挂加成");
            Assert.AreEqual(ActionVerb.SecretDuel, e.Actions[1].Verb, "再打对抗");
            Assert.AreEqual("3", e.Actions[0].Args[0], "加成 +3");
            Assert.AreEqual("子类别:吸血鬼,法师,魔宠", e.Actions[0].Args[1],
                "只加展示的三类牌之一（逗号＝任一中选）");
        }

        // ==================== ② CQ032 传闻 ＋ 梦魇 +2 ====================

        /// <summary>传闻**无条件**（持续授予关键词）；②的顺序与筛选串；③整条不声明。</summary>
        public void TestCq032_传闻与梦魇加成()
        {
            var tmpl = Load("CQ032_xunyoudeligelaituo");
            Assert.AreEqual(3, tmpl.EffectDataList.Count, "①传闻 ②进场对抗 ③赢得对抗封印＋夺控（NP49 已落地）");

            var famous = Find(tmpl, "CQ032_1_Famous");
            Assert.IsNotNull(famous, "应有传闻词条");
            Assert.AreEqual(EffectTiming.Continuous, famous.Timing, "传闻＝持续授予（触发模板由关键词合成）");
            Assert.IsTrue(tmpl.HasInherentKeyword(FamousKeywordRule.Keyword), "传闻是卡面印刷关键词");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword(FamousKeywordRule.Keyword),
                "传闻没有前提 ⇒ 算无条件印刷词条（与 CQ037 的【隐秘】传闻区分）");

            var duel = Find(tmpl, "CQ032_2_SecretDuelWithBonus2ForNightmare");
            Assert.IsNotNull(duel, "应有进场触发");
            Assert.AreEqual(EffectTiming.EnterTrigger, duel.Timing, "时机＝进场触发");
            Assert.AreEqual(ActionVerb.NextSecretDuelBonus, duel.Actions[0].Verb, "先挂加成");
            Assert.AreEqual("2", duel.Actions[0].Args[0], "加成 +2");
            Assert.AreEqual("子类别:梦魇", duel.Actions[0].Args[1], "只加展示的梦魇牌");
            Assert.AreEqual(ActionVerb.SecretDuel, duel.Actions[1].Verb, "再打对抗");

            var seal = Find(tmpl, "CQ032_3_SealGraveCardOnEnemyThenStealIfNightmare");
            Assert.IsNotNull(seal, "③（墓地取牌封印＋夺控）NP49 已落地，应有实效果而非空壳");
            Assert.AreEqual(EffectTiming.OnSecretDuelWon, seal.Timing, "时机＝赢得隐秘对抗");
            Assert.AreEqual(ActionVerb.Seal, seal.Actions[0].Verb, "先封印");
            Assert.AreEqual("墓地", seal.Actions[0].Args[0], "被封印者取自**墓地**");
            Assert.AreEqual(ActionVerb.GainControl, seal.Actions[1].Verb, "再夺控");
        }

        // ==================== ③ CQ027 混乱 ＋ 不能移动 ====================

        /// <summary>
        /// 「混乱」真授予关键词；「不能移动」**真拦** `MoveCardToArea`（机动/效果移动/置换的唯一收口）。
        /// 反向验证：删掉 `CQ027_2_CannotMove` 的 `StaticEffects` ⇒ 第二条断言红。
        /// </summary>
        public void TestCq027_混乱与不能移动()
        {
            var game = NewGame();
            var tmpl = Load("CQ027_gugenlingzhu");
            var card = OnField(game, tmpl);
            Assert.IsTrue(card.HasActiveKeyword("混乱"), "本卡应具「混乱」关键词");

            var areas = Areas(game);
            string from = card.ZoneDetailId;
            Assert.AreEqual(areas[0], from, "前置：在第一个地区");
            game.CardManager.MoveCardToArea(card, areas[1]);
            Assert.AreEqual(from, card.ZoneDetailId, "「不能移动」⇒ 移动被拒，仍在原地区");
        }

        /// <summary>同一张卡上「不能移动」与「混乱」各占一条效果，别混成一条（否则删一条两条都失效）。</summary>
        public void TestCq027_两条词条分离()
        {
            var tmpl = Load("CQ027_gugenlingzhu");
            Assert.AreEqual(5, tmpl.EffectDataList.Count,
                "3 条词条（混乱 / 不能移动 / 【暴露】非资产）＋ NP51 准备步骤触发 ＋ NP48 墓地行动");
            var move = Find(tmpl, "CQ027_2_CannotMove");
            Assert.IsNotNull(move, "应有不能移动条目");
            Assert.AreEqual(StaticKind.CannotMoveWhileUnattached, move.StaticEffects[0].Kind,
                "复用既有静止种类（JC121/JZ062 同款）");
            Assert.AreEqual(ZoneScope.AreaZone, move.Scope, "只在争夺区生效（卡不在场时不拦）");
            // 【2026-11-17 用户裁定 A7/A11】「【X】只管紧邻词条」⇒ `非资产` 吃【暴露】，本轮已落地
            var nonAsset = Find(tmpl, "CQ027_3_NonAssetIfExposed");
            Assert.IsNotNull(nonAsset, "A11 裁定后「【暴露】非资产」应已声明");
            Assert.IsNotNull(nonAsset.PrereqSpec, "非资产必须带【暴露】前提（前缀只管紧邻词条）");
            Assert.AreEqual(PrereqKind.CouncilMark, nonAsset.PrereqSpec.Kind, "前提种类＝秘社标志");
            Assert.AreEqual(CouncilMarks.Exposed, nonAsset.PrereqSpec.Param, "前提是【暴露】而不是【隐秘】");
        }

        // ==================== ④ CQ036 两条触发放［黑刀］ ====================

        /// <summary>
        /// 「或」＝两个时机 ⇒ 必须拆成两条 `EffectId`（红线）；门禁逐字：法术＝`类别:事务;子类别:法术`＋本方；
        /// 对抗支路＝`WinnerIsSelf`；两条都往**自身**放［黑刀］。
        /// </summary>
        public void TestCq036_两条触发放黑刀()
        {
            var tmpl = Load("CQ036_fangbaogouzhuangtiba");
            Assert.AreEqual(2, tmpl.EffectDataList.Count, "「或」拆两条（末句缺 NP50）");

            var played = Find(tmpl, "CQ036_1_BlackBladeOnSorceryPlayed");
            Assert.IsNotNull(played, "应有『打出法术牌』触发");
            Assert.AreEqual(EffectTiming.OnCardPlayed, played.Timing, "时机＝打牌");
            Assert.AreEqual("类别:事务;子类别:法术", played.EventCardFilter, "只认法术牌（事务＋法术）");
            Assert.AreEqual("本方", played.EventCardRelation, "只认本方打出的");
            Assert.AreEqual(ActionVerb.PlaceCounter, played.Actions[0].Verb, "动作＝放标志");
            Assert.AreEqual("黑刀", played.Actions[0].Args[0], "标志名＝黑刀");
            Assert.AreEqual("1", played.Actions[0].Args[1], "一个");
            Assert.AreEqual("自身", played.Actions[0].Args[2], "放在本卡自己身上");

            var won = Find(tmpl, "CQ036_2_BlackBladeOnDuelWon");
            Assert.IsNotNull(won, "应有『赢隐秘对抗』触发");
            Assert.AreEqual(EffectTiming.OnSecretDuelWon, won.Timing, "时机＝隐秘对抗获胜");
            Assert.AreEqual("WinnerIsSelf", won.Condition?.Predicate, "只在本方获胜时");
            Assert.AreEqual("自身", won.Actions[0].Args[2], "同样放自己身上");
            Assert.AreEqual("黑刀", won.Actions[0].Args[0], "标志名＝黑刀");
        }
    }
}
