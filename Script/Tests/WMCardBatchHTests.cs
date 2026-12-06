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
    /// 【WM 卡效果·批 H】2026-11-17 —— 台账 ⛔ 里"条件组合"与"事件上下文"两条：WM005-1、WM006-4。
    ///
    /// 本批**新增两个原语通道**（都不是新动作，只补"事实"与"连接"）：
    ///  · `EffectCondition` 的 **多谓词 AND**：`Predicate = "A&amp;B"`，每段可带内联参数 `谓词|参数`。
    ///    解决"一个 `Predicate` 槽放不下两条门禁"（`BranchPredicate` 是二选一分支，不是同时成立）。
    ///  · `OnDraw` 的**阶段事实**：`TriggerContext.IsDrawStepDraw`（广播那一刻按
    ///    `CurrentPhase == TurnPhase.StartDraw` 快照）＋ 收集期过滤 `EffectData.NotInDrawStepOnly`。
    ///    解决"步骤抓牌"与"效果抓牌"走同一入口、事后回读阶段已经变了的空档。
    ///
    /// 两条卡：
    ///  · WM005-1「在本次隐秘对抗后，若你的资产区具有【黄血】，抓一张牌」——
    ///    参与者门禁引擎内建；【黄血】＝`AssetLoyaltyAtLeast("颜色:黄,1;领域:血,1")`（`;` 段即 AND）。
    ///  · WM006-4「当对手在非抓牌步骤抓牌时，若本方秘社上没有【暴露】，你可以抓等量的牌」——
    ///    `TriggerByEnemy&amp;CouncilMarkEquals|暴露,0` ＋ `NotInDrawStepOnly` ＋ `$X`＝本批张数。
    /// </summary>
    public class WMCardBatchHTests : TestRunner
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

        private static List<StackEffectInstance> Collect(GameInitializer g, CardInstance self, GameEvent evt, TriggerContext ctx)
        {
            var bus = new GameEventBus();
            var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => new List<CardInstance> { self },
                RunTriggerPhase = list => found.AddRange(list),
            };
            bus.Emit(evt, ctx);
            return found;
        }

        private static int CountCollected(GameInitializer g, CardInstance self, string effectId, TriggerContext ctx)
        {
            var found = Collect(g, self, GameEvent.OnDraw, ctx).WithEffectId(effectId);
            return found.Count;
        }

        // ==================== WM005 剑宫使节 · 隐秘后续句 ====================

        [Scenario("SCN-WM005-WIRING-F059CE8CC2")]
        public void TestWM005_隐秘后续句黄血双门禁()
        {
            var tmpl = Load("WM005_jiangongshijie");
            var e = Find(tmpl, "WM005_1_DrawAfterDuelIfYellowBlood");
            Assert.IsNotNull(e, "WM005-1 必须存在（隐秘能力值的后续句要独立成条）");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, e.Timing, "「在本次隐秘对抗后」＝OnSecretDuelEnded（含平手）");
            Assert.IsNotNull(e.Condition, "【黄血】必须声明资产区条件");
            Assert.AreEqual("AssetLoyaltyAtLeast", e.Condition.Predicate, "资产区颜色/领域忠诚走 AssetLoyaltyAtLeast");
            Assert.AreEqual("颜色:黄,1;领域:血,1", e.Condition.Param, "【黄血】＝黄颜色 ∧ 血领域（`;` 段即 AND）");
            Assert.IsFalse(e.Forced, "隐秘段可在触发排序时放弃");
            Assert.IsNotNull(e.Actions);
            Assert.AreEqual(1, e.Actions.Count, "只抓一张");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[0].Verb, "动作＝抓牌");
            Assert.AreEqual("1", e.Actions[0].Args[0], "抓 1 张");
        }

        public void TestWM005_黄血必须两个图标同时具有()
        {
            var g = JzWmFixture.Game();
            var card = JzWmFixture.Field(g, Load("WM005_jiangongshijie"), 1);
            const string pred = "AssetLoyaltyAtLeast";
            const string param = "颜色:黄,1;领域:血,1";

            Assert.IsFalse(JzWmFixture.Condition(g, card, pred, param), "资产区空 ⇒ 不满足");

            JzWmFixture.Asset(g, 1, CardColor.Yellow);
            Assert.IsFalse(JzWmFixture.Condition(g, card, pred, param), "只有【黄】⇒ 仍不满足（`;` 是 AND，不是 OR）");

            JzWmFixture.Asset(g, 1, CardColor.Brown, MagicDomain.Blood);
            Assert.IsTrue(JzWmFixture.Condition(g, card, pred, param), "【黄】＋【血】同时具有 ⇒ 满足");
        }

        // ==================== WM006 阿兰斯托曼v3．0 · 对手步骤外抓牌 ====================

        [Scenario("SCN-WM006-WIRING-2C56DF982E")]
        public void TestWM006_对手步骤外抓牌触发声明()
        {
            var tmpl = Load("WM006_alansituomanv30");
            var e = Find(tmpl, "WM006_4_DrawWhenEnemyDrawsOutsideDrawStep");
            Assert.IsNotNull(e, "WM006-4 必须存在");
            Assert.AreEqual(EffectTiming.OnDraw, e.Timing, "抓牌时机");
            Assert.IsNotNull(e.Condition, "两条门禁要同时成立");
            Assert.AreEqual("TriggerByEnemy&CouncilMarkEquals|暴露,0", e.Condition.Predicate,
                "对手抓牌 ∧ 本方秘社无【暴露】（`&`＝AND、`|`＝段内参数）");
            Assert.IsTrue(e.NotInDrawStepOnly, "「非抓牌步骤」走收集期过滤（阶段事实在广播时快照）");
            Assert.AreEqual("事件数量", e.ValueExpr, "X＝本批抓牌张数");
            Assert.IsFalse(e.Forced, "卡文「你可以」⇒ 可选触发");
            Assert.IsNotNull(e.Actions);
            Assert.AreEqual(ActionVerb.Draw, e.Actions[0].Verb, "动作＝抓牌");
            Assert.AreEqual("$X", e.Actions[0].Args[0], "抓等量的牌（占位符）");
        }

        public void TestWM006_只有对手步骤外抓牌才收集()
        {
            var g = JzWmFixture.Game();
            var self = JzWmFixture.Field(g, Load("WM006_alansituomanv30"), 1);
            const string id = "WM006_4_DrawWhenEnemyDrawsOutsideDrawStep";

            Assert.AreEqual(1, CountCollected(g, self, id, new TriggerContext
            {
                TriggeringPlayerId = 2, IsDrawStepDraw = false, ExtraInt = 2,
            }), "对手在步骤外抓牌 ⇒ 收集一次");

            Assert.AreEqual(0, CountCollected(g, self, id, new TriggerContext
            {
                TriggeringPlayerId = 2, IsDrawStepDraw = true, ExtraInt = 1,
            }), "抓牌步骤里的抓牌 ⇒ 不收集（NotInDrawStepOnly）");

            Assert.AreEqual(0, CountCollected(g, self, id, new TriggerContext
            {
                TriggeringPlayerId = 1, IsDrawStepDraw = false, ExtraInt = 1,
            }), "自己抓牌 ⇒ 不收集（TriggerByEnemy）");

            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.AreEqual(0, CountCollected(g, self, id, new TriggerContext
            {
                TriggeringPlayerId = 2, IsDrawStepDraw = false, ExtraInt = 1,
            }), "本方秘社有【暴露】⇒ 整条不收集（CouncilMarkEquals 暴露,0）");
        }

        // ==================== 原语层：AND 与阶段事实本身 ====================

        public void Test条件AND_全真才真且支持段内参数()
        {
            var g = JzWmFixture.Game();
            var card = JzWmFixture.Field(g, JzWmFixture.Probe("and-probe"), 1);

            // 两段都为真：`CardMarkerAtLeast` 缺省数时间标志、`TriggerBySelf` 需引发者＝控制者
            Assert.IsTrue(g.EffectEngine.EvaluateCondition("TriggerBySelf&CardMarkerAtLeast|时间标志,0", card, null,
                triggeringPlayerId: 1, param: null), "段内参数生效且两段都真 ⇒ 真");

            // 后一段为假：时间标志要求 ≥1
            Assert.IsFalse(g.EffectEngine.EvaluateCondition("TriggerBySelf&CardMarkerAtLeast|时间标志,1", card, null,
                triggeringPlayerId: 1, param: null), "后一段不满足 ⇒ 整条假（AND）");

            // 前一段为假
            Assert.IsFalse(g.EffectEngine.EvaluateCondition("TriggerBySelf&CardMarkerAtLeast|时间标志,0", card, null,
                triggeringPlayerId: 2, param: null), "前一段不满足 ⇒ 整条假（不是 OR）");

            // 无 `&` 的写法逐字不变
            Assert.IsTrue(g.EffectEngine.EvaluateCondition("TriggerBySelf", card, null, triggeringPlayerId: 1),
                "单谓词路径不受影响");
        }

        public void TestWM006_抓牌收口把阶段事实写进上下文()
        {
            // 直接验发点：`OnDraw` 的第 4 参即阶段事实，缺省 false（旧调用点语义不变）。
            var bus = new GameEventBus();
            TriggerContext seen = null;
            bus.SetDispatch((evt, ctx) => { if (evt == GameEvent.OnDraw) seen = ctx; });
            var emit = new TriggerEmitPoints(bus);
            emit.OnDraw(null, 2, 3, inDrawStep: true);
            Assert.IsNotNull(seen, "应广播一次 OnDraw");
            Assert.IsTrue(seen.IsDrawStepDraw, "inDrawStep=true ⇒ 上下文带阶段事实");
            Assert.AreEqual(3, seen.ExtraInt, "本批张数照旧透传");

            emit.OnDraw(null, 2, 1);
            Assert.IsFalse(seen.IsDrawStepDraw, "缺省 ⇒ 非步骤抓牌（旧调用点语义不变）");
        }
    }
}
