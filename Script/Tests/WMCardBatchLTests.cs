using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 L】2026-11-17 —— 关键词／转变／隐秘对抗这一组（6 张整卡新建 + WM031 补第 3 条）。
    ///
    /// 本批判据全是**声明面**断言（卡文 ↔ `EffectData` 字段逐项对应），因为这几条都用既有通道，
    /// 没有新增引擎件：
    ///  · 「【暴露】X」「【隐秘】X」不是无条件关键字，而是**条件授予**（`PrereqSpec=CouncilMark`）——
    ///    写成无条件会让"不能被秘密派遣/声望/机动"在无标志时也生效，是本项目最常见的错法之一。
    ///  · 「每回合首次」＝`MaxUsesPerTurn = 1`（重置步骤清零）；不要另造"首次"标志。
    ///  · 「本次对抗中你获得+1」＝`NextSecretDuelBonus` **排在** `SecretDuel` 之前（顺序反了加成不算）。
    ///  · 「本回合首次有指示物置于本卡上」＝`OnMarkerPlaced` ＋ `EventCardMustBeSelf`
    ///    （`OnMarkerPlaced` 的 `ContextCard` 就是收到标志的那张卡）。
    /// </summary>
    public class WMCardBatchLTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/WM/";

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

        private static bool GrantsKeyword(EffectData e, string kw)
        {
            if (e?.ContinuousGrants == null) return false;
            foreach (var g in e.ContinuousGrants)
                if (g != null && g.Kind == "Keyword" && g.Value == kw) return true;
            return false;
        }

        // ==================== WM022 阴影之子 ====================

        [Scenario("SCN-WM022-WIRING-735B9C3C84")]
        [Scenario("SCN-WM022-WIRING-49C345C620")]
        public void TestWM022_现身强制隐抗与每回合首次弃牌()
        {
            var tmpl = Load("WM022_yinyingzhizi");

            var e1 = Find(tmpl, "WM022_1_UncoverSecretDuel");
            Assert.IsNotNull(e1, "WM022-1/2 现身强制隐抗必须存在");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e1.Timing, "「现身」＝UncoverTrigger");
            Assert.IsTrue(e1.Forced, "卡文写「强制」⇒ Forced=true");
            Assert.AreEqual(1, e1.Actions.Count, "只有一条动作");
            Assert.AreEqual(ActionVerb.SecretDuel, e1.Actions[0].Verb, "「进行一次隐秘对抗」＝SecretDuel 动词");

            var e2 = Find(tmpl, "WM022_2_FirstDuelWinDiscard");
            Assert.IsNotNull(e2, "WM022-3 每回合首次赢得隐抗必须存在");
            Assert.AreEqual(EffectTiming.OnSecretDuelWon, e2.Timing, "「赢得隐秘对抗时」＝OnSecretDuelWon（平手不广播）");
            Assert.AreEqual("WinnerIsSelf", e2.Condition?.Predicate, "胜者必须是本卡控制者（当事人谓词白名单内）");
            Assert.IsTrue(e2.FirstSecretDuelWinThisTurnOnly, "只响应每回合首次胜利事件");
            Assert.AreEqual(ActionVerb.Discard, e2.Actions[0].Verb, "「弃一张手牌」＝Discard");
            Assert.AreEqual("1", e2.Actions[0].Args[0], "弃 1 张");
            Assert.AreEqual(TargetKind.Player, e2.Target.Kind);
            Assert.IsTrue(e2.Target.NeedsSelection);
            Assert.AreEqual("目标玩家", e2.Actions[0].Args[1]);
        }

        // ==================== WM023 庄园仆役 ====================

        [Scenario("SCN-WM023-WIRING-C5CFF3EB95")]
        [Scenario("SCN-WM023-WIRING-7362B74CBA")]
        [Scenario("SCN-WM023-WIRING-A230B970AE")]
        public void TestWM023_暴露公开迟缓与从手牌放置()
        {
            var tmpl = Load("WM023_jinzhidezhenzhu");

            var pub = Find(tmpl, "WM023_1_ExposedPublic");
            Assert.IsNotNull(pub, "【暴露】公开必须存在");
            Assert.AreEqual(EffectTiming.Continuous, pub.Timing, "关键字授予是持续效果");
            Assert.AreEqual(PrereqKind.CouncilMark, pub.PrereqSpec?.Kind, "【暴露】＝秘社标志前提");
            Assert.AreEqual(CouncilMarks.Exposed, pub.PrereqSpec?.Param, "前提是【暴露】而不是【隐秘】");
            Assert.AreEqual(1, pub.PrereqSpec?.Amount, "至少 1 个");
            Assert.IsTrue(GrantsKeyword(pub, "公开"), "授予「公开」");

            var slow = Find(tmpl, "WM023_2_Slow");
            Assert.IsNotNull(slow, "迟缓必须存在");
            Assert.IsTrue(GrantsKeyword(slow, "迟缓"), "迟缓是无条件关键字（卡文没有【暴露】前缀）");

            var act = Find(tmpl, "WM023_3_ActionPlayFromHand");
            Assert.IsNotNull(act, "行动1 从手牌放置必须存在");
            Assert.AreEqual(EffectTiming.CharacterActivated, act.Timing, "角色行动能力");
            Assert.AreEqual("行动", act.ActivateWindow, "卡文写「行动」");
            Assert.AreEqual(1, act.Cost, "行动1＝费用 1");
            Assert.AreEqual("横置本角色", act.ActivateCondition, "「横置」是发动代价");
            Assert.IsTrue(act.NeedsAreaTarget, "「选择目标地区」");
            Assert.AreEqual(ActionVerb.PlaceHandCardToArea, act.Actions[0].Verb, "从手牌放置进场");
            StringAssertContains(act.Actions[0].Args[0], "子类别:法师,吸血鬼", "子类别段是逗号＝或");
            StringAssertContains(act.Actions[0].Args[0], "类别:角色", "只放角色牌");
            Assert.AreEqual("正面", act.Actions[0].Args[1], "「放置进场」＝正面（不是暗藏）");
            Assert.AreEqual("目标地区", act.Actions[0].Args[2], "落在选择的地区");
        }

        // ==================== WM031 凌虐恶魔（第 3 条） ====================

        [Scenario("SCN-WM031-WIRING-5626A299FD")]
        public void TestWM031_首次指示物每位玩家各受一点创伤()
        {
            var tmpl = Load("WM031_lingnveemo");
            var e = Find(tmpl, "WM031_3_FirstCounterTraumaEachPlayer");
            Assert.IsNotNull(e, "WM031-3 强制触发必须存在");
            Assert.AreEqual(EffectTiming.OnMarkerPlaced, e.Timing, "「指示物标志置于其上」＝OnMarkerPlaced");
            Assert.IsTrue(e.Forced, "卡文写「强制触发」");
            Assert.IsTrue(e.EventCardMustBeSelf, "必须是**本卡**收到标志，别的卡放标志不能触发");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "「本回合中首次」＝每回合 1 次");
            Assert.AreEqual(ActionVerb.EachPlayerPick, e.Actions[0].Verb, "「每位玩家各选择一个其所操控的角色」");
            Assert.AreEqual("争夺区", e.Actions[0].Args[0], "候选来自场上争夺区");
            StringAssertContains(e.Actions[0].Args[1], "类别:角色", "只选角色");
            Assert.AreEqual("创伤:1", e.Actions[0].Args[3], "处置＝1 点创伤（伤害来源＝本卡）");
        }

        // ==================== WM048 / ZHWM048 易形者两面 ====================

        [Scenario("SCN-WM048-WIRING-D7CA16FDD6")]
        [Scenario("SCN-WM048-WIRING-777C39E48C")]
        public void TestWM048_隐秘声望与快速转变()
        {
            var tmpl = Load("WM048_lindongzhifengyingdila");

            var renown = Find(tmpl, "WM048_1_StealthRenown");
            Assert.IsNotNull(renown, "【隐秘】声望必须存在");
            Assert.AreEqual(CouncilMarks.Secret, renown.PrereqSpec?.Param, "前提是【隐秘】");
            Assert.IsTrue(GrantsKeyword(renown, "声望"), "授予「声望」");

            var tr = Find(tmpl, "WM048_2_QuickTransform");
            Assert.IsNotNull(tr, "快速行动1 转变必须存在");
            Assert.AreEqual("快速", tr.ActivateWindow, "卡文写「快速行动」");
            Assert.AreEqual(1, tr.Cost, "快速行动1");
            Assert.AreEqual("", tr.ActivateCondition ?? "", "「转变」不横置（卡文没有横置）");
            Assert.AreEqual(ActionVerb.TransformCard, tr.Actions[0].Verb, "转变＝TransformCard");
            Assert.AreEqual("自身", tr.Actions[0].Args[0], "转变自身");
        }

        public void TestZHWM048_隐秘机动与转变()
        {
            var tmpl = Load("ZHWM048_lindongzhifengyingdila");
            var man = Find(tmpl, "ZHWM048_1_StealthManeuver");
            Assert.IsNotNull(man, "【隐秘】机动必须存在");
            Assert.AreEqual(EffectTiming.ManeuverTrigger, man.Timing,
                "机动是触发式能力（对抗阶段开始时的可选移动），不是持续授予");
            Assert.AreEqual("CouncilMarkAtLeast", man.Condition?.Predicate, "【隐秘】前提要走收集期条件");
            Assert.AreEqual("隐秘,1", man.Condition?.Param, "本方秘社至少 1 个【隐秘】");

            var tr = Find(tmpl, "ZHWM048_2_QuickTransform");
            Assert.IsNotNull(tr, "背面也有快速行动1 转变");
            Assert.AreEqual(ActionVerb.TransformCard, tr.Actions[0].Verb, "转变回正面");
        }

        // ==================== ZHWM026 卡迪纳家族密使 ====================

        [Scenario("SCN-ZHWM026-SPIRIT-PREP-TRANSFORM")]
        public void TestZHWM026_灵体与准备步骤转变()
        {
            var tmpl = Load("ZHWM026_guniweier");
            var spirit = Find(tmpl, "ZHWM026_1_Spirit");
            Assert.IsNotNull(spirit, "灵体必须存在");
            Assert.IsTrue(GrantsKeyword(spirit, "灵体"), "授予「灵体」");

            var tr = Find(tmpl, "ZHWM026_2_PrepTransformIfOpponentHandLe3");
            Assert.IsNotNull(tr, "准备步骤转变必须存在");
            Assert.AreEqual(EffectTiming.OnTurnStarted, tr.Timing, "「准备步骤触发」＝OnTurnStarted");
            Assert.IsFalse(tr.Forced, "卡文没有「强制」⇒ 可选");
            Assert.AreEqual("OpponentHandLe3", tr.Condition?.Predicate, "敌方手牌 ≤3");
            Assert.AreEqual(ActionVerb.TransformCard, tr.Actions[0].Verb, "转变自身");
        }

        // ==================== WM049 灯塔看护人 ====================

        [Scenario("SCN-WM049-WIRING-D63EA7C38C")]
        [Scenario("SCN-WM049-WIRING-8B1DE0B159")]
        [Scenario("SCN-WM049-WIRING-7EA7F47163")]
        public void TestWM049_分值唯一与三条效果()
        {
            var tmpl = Load("WM049_dengtakanhuren");
            Assert.AreEqual(1, tmpl.Score, "「1分值」是卡数据（Score=1）");
            Assert.IsTrue(tmpl.IsUnique, "「唯一」是卡数据（IsUnique）");

            var pub = Find(tmpl, "WM049_1_ExposedPublic");
            Assert.IsNotNull(pub, "【暴露】公开必须存在");
            Assert.AreEqual(CouncilMarks.Exposed, pub.PrereqSpec?.Param, "前提是【暴露】");

            var duel = Find(tmpl, "WM049_2_UncoverSecretDuelPlus1");
            Assert.IsNotNull(duel, "现身强制隐抗必须存在");
            Assert.IsTrue(duel.Forced, "卡文写「强制触发」");
            Assert.AreEqual(1, duel.Actions.Count, "本次加成由隐秘对抗动作持有");
            Assert.AreEqual(ActionVerb.SecretDuel, duel.Actions[0].Verb, "进行一次隐秘对抗");
            Assert.AreEqual("加成|自己||+1", duel.Actions[0].Args[0], "现身对抗自身 +1");

            var prep = Find(tmpl, "WM049_3_PrepToScoreIfTripleSecret");
            Assert.IsNotNull(prep, "准备步骤入计分区必须存在");
            Assert.AreEqual(EffectTiming.OnTurnStarted, prep.Timing, "准备步骤");
            Assert.AreEqual("隐秘,3", prep.Condition?.Param, "本方秘社【隐秘】×3");
            Assert.AreEqual(ActionVerb.MoveToZone, prep.Actions[0].Verb, "置入计分区");
            Assert.AreEqual("自身", prep.Actions[0].Args[0], "把自己置入");
            Assert.AreEqual("计分区", prep.Actions[0].Args[1], "去向＝计分区");
        }

        private static void StringAssertContains(string haystack, string needle, string message)
            => Assert.IsTrue((haystack ?? "").Contains(needle), message + $"（实际：{haystack}）");
    }
}
