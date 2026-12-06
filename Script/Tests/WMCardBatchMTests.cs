using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 M】2026-11-17 —— 事务卡与"牌上标志作代价"的检索：
    ///
    ///  · WM007 天国之火：隐秘段触发（`OnSecretDuelEnded`）＋「【黄】**或**【心心】」的 OR 组合；
    ///    快速行动＝`PlayTiming.Response`；「已横置的目标角色」＝`TargetRestriction.Tapped`。
    ///  · WM077 智囊团：「时间标志1」＝进场强制放标志（不是关键字）；「自本卡移除一个时间标志」
    ///    是**发动代价**（`CounterCost`），不是结算内动作；检索去向 `牌库顶` 自带"先洗牌再落位"。
    ///  · WM058-2 现身清敌方势力标志：`RemoveToken{"势力标志","全部","对手","本地区"}`。
    /// </summary>
    public class WMCardBatchMTests : TestRunner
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

        private static bool HasRestriction(TargetSpec spec, TargetRestriction r)
        {
            if (spec?.Restrictions == null) return false;
            foreach (var x in spec.Restrictions) if (x == r) return true;
            return false;
        }

        [Scenario("SCN-WM007-WIRING-55F9B99E2D")]
        [Scenario("SCN-WM007-WIRING-BDE462B1BB")]
        public void TestWM007_隐秘后横置与快速行动伤害()
        {
            var tmpl = Load("WM007_tianguozhihuo");
            Assert.AreEqual(2, tmpl.SecretValue, "「隐秘：+2」是卡数据");

            var tap = Find(tmpl, "WM007_2_TapAfterDuelIfYellowOrHeart");
            Assert.IsNotNull(tap, "隐秘段触发必须存在");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, tap.Timing, "「在本次隐秘对抗后」＝含平手的结束点");
            StringAssertContains(tap.Condition?.Predicate, "||", "【黄】或【心心】＝OR 组合");
            StringAssertContains(tap.Condition?.Predicate, "AssetLoyaltyAtLeast|颜色:黄,1", "第一段＝资产区黄色忠诚≥1");
            StringAssertContains(tap.Condition?.Predicate, "心灵领域忠诚≥2（资产区心心）", "第二段＝资产区心心");
            Assert.AreEqual(TargetKind.Character, tap.Target?.Kind, "目标是角色");
            Assert.IsFalse(HasRestriction(tap.Target, TargetRestriction.Friendly), "卡文没写「本方」⇒ 不限归属");
            Assert.AreEqual(ActionVerb.Tap, tap.Actions[0].Verb, "「横置」＝Tap");

            var dmg = Find(tmpl, "WM007_3_QuickDamageTapped");
            Assert.IsNotNull(dmg, "快速行动伤害必须存在");
            Assert.AreEqual(EffectTiming.OnSorceryCast, dmg.Timing, "事务卡效果＝OnSorceryCast");
            Assert.AreEqual(PlayTiming.Response, dmg.PlayTiming, "「快速行动」＝可作为响应打出");
            Assert.IsTrue(HasRestriction(dmg.Target, TargetRestriction.Tapped), "「已横置的目标角色」");
            Assert.AreEqual("4", dmg.Actions[0].Args[0], "4 点伤害");
        }

        [Scenario("SCN-WM077-WIRING-053E2E78C3")]
        [Scenario("SCN-WM077-WIRING-55B60D9360")]
        public void TestWM077_时间标志作代价的检索()
        {
            var tmpl = Load("WM077_zhinangtuan");

            var marker = Find(tmpl, "WM077_1_TimeMarker1");
            Assert.IsNotNull(marker, "时间标志1 必须存在");
            Assert.AreEqual(EffectTiming.EnterTrigger, marker.Timing, "「时间标志1」＝进场强制触发");
            Assert.IsTrue(marker.Forced, "进场强制");
            Assert.AreEqual(ActionVerb.PlaceCounter, marker.Actions[0].Verb, "放的是**卡上标志**（不是势力标志）");
            Assert.AreEqual("时间标志", marker.Actions[0].Args[0], "标志名");
            Assert.AreEqual("自身", marker.Actions[0].Args[2], "放在本卡上");

            var search = Find(tmpl, "WM077_2_RemoveMarkerSearchToDeckTop");
            Assert.IsNotNull(search, "检索能力必须存在");
            Assert.AreEqual("行动", search.ActivateWindow, "卡文写「行动」");
            Assert.IsNotNull(search.CounterCost, "「自本卡移除一个时间标志」＝发动代价");
            Assert.AreEqual("时间标志", search.CounterCost.Markers[0], "代价标志");
            Assert.AreEqual(1, search.CounterCost.Amount, "移除 1 个");
            Assert.AreEqual(ActionVerb.Search, search.Actions[0].Verb, "检索");
            StringAssertContains(search.Actions[0].Args[0], "子类别:策略,计划,阴谋", "三类事务子类别（逗号＝或）");
            Assert.AreEqual("牌库顶", search.Actions[0].Args[1], "去向＝牌库顶（实现里先洗牌再落位）");
            StringAssertContains(search.Actions[0].Args[2], "展示", "先展示该牌");
        }

        [Scenario("SCN-WM058-WIRING-285275A118")]
        public void TestWM058_现身清敌方势力标志()
        {
            var tmpl = Load("WM058_tanhuangdaoqiansi");
            var e = Find(tmpl, "WM058_2_UncoverRemoveEnemyMarksInArea");
            Assert.IsNotNull(e, "现身触发必须存在");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing, "「现身触发」");
            Assert.IsFalse(e.Forced, "卡文没有「强制」");
            Assert.AreEqual(ActionVerb.RemoveToken, e.Actions[0].Verb, "移除标志");
            Assert.AreEqual("势力标志", e.Actions[0].Args[0], "势力标志（不是卡上标志）");
            Assert.AreEqual("全部", e.Actions[0].Args[1], "全部移除");
            Assert.AreEqual("对手", e.Actions[0].Args[2], "只移除敌方的");
            Assert.AreEqual("本地区", e.Actions[0].Args[3], "范围＝本地区");
        }

        private static void StringAssertContains(string haystack, string needle, string message)
            => Assert.IsTrue((haystack ?? "").Contains(needle), message + $"（实际：{haystack}）");
    }
}
