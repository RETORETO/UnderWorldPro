using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    public class JzWmEventPrimitiveTests : TestRunner
    {
        public void TestWM082_目的地区类别或毁灭门禁且缺地区不放行()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("moving");
            var e = Trigger(EffectTiming.OnMove); e.EventAreaSubCategories = "荒野,山脉";
            e.EventAreaDestroyedAlternative = true; t.EffectDataList.Add(e);
            var source = JzWmFixture.Field(g, t);
            var ctx = new TriggerContext { SourceCard = source, ContextCard = source, TargetAreaId = "" };
            Assert.AreEqual(0, Collect(g, source, GameEvent.OnMove, ctx).Count, "缺目的地区不能成立");
            ctx.TargetAreaId = source.ZoneDetailId;
            e.EventAreaSubCategories = "不存在的地区类别";
            Assert.AreEqual(0, Collect(g, source, GameEvent.OnMove, ctx).Count, "非匹配地区不触发");
            g.AreaManager.AddDestroyMark(source.ZoneDetailId);
            Assert.AreEqual(1, Collect(g, source, GameEvent.OnMove, ctx).Count, "已毁灭作为 OR 分支");
            e.EventAreaDestroyedAlternative = false;
            Assert.AreEqual(0, Collect(g, source, GameEvent.OnMove, ctx).Count, "未声明毁灭分支则不放行");
            g.AreaManager.GetAreaInstance(source.ZoneDetailId).Grant("SubCategory", "山脉");
            e.EventAreaSubCategories = "荒野,山脉";
            Assert.AreEqual(1, Collect(g, source, GameEvent.OnMove, ctx).Count, "类别 OR 分支含运行期地区类别");
        }
        private static EffectData Trigger(EffectTiming timing) => new EffectData
        { EffectId = "event-probe", Timing = timing, TriggerCovertMode = CovertTriggerMode.Either,
          Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false } };

        private static List<StackEffectInstance> Collect(GameInitializer g, CardInstance self, GameEvent evt,
            TriggerContext context)
        {
            var bus = new GameEventBus(); var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus) { EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => new List<CardInstance> { self }, RunTriggerPhase = list => found.AddRange(list) };
            bus.Emit(evt, context); return found;
        }
        public void TestJZ064_旁观封印不改变旧自身封印()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("observer");
            var e = Trigger(EffectTiming.OnSealedOther); t.EffectDataList.Add(e);
            var self = JzWmFixture.Field(g, t); var other = JzWmFixture.Field(g, JzWmFixture.Probe("sealed"));
            var ctx = new TriggerContext { SourceCard = other, ContextCard = other };
            Assert.AreEqual(1, Collect(g, self, GameEvent.OnSealed, ctx).Count, "旁观者能够收集");
            e.Timing = EffectTiming.OnSealed;
            Assert.AreEqual(0, Collect(g, self, GameEvent.OnSealed, ctx).Count, "旧自身语义不扩大");
        }
        public void TestWM066_封印宿主的类别和阵营独立于被封印卡()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("observer");
            var e = Trigger(EffectTiming.OnSealedOther); e.SealedOnFriendlyCharacterOrAttachment = true;
            t.EffectDataList.Add(e); var self = JzWmFixture.Field(g, t);
            var other = JzWmFixture.Field(g, JzWmFixture.Probe("enemy"), 2);
            var ctx = new TriggerContext { SourceCard = other, ContextCard = other, SealedHost = self };
            Assert.AreEqual(1, Collect(g, self, GameEvent.OnSealed, ctx).Count, "敌方牌封在本方宿主也算");
            ctx.SealedHost = other;
            Assert.AreEqual(0, Collect(g, self, GameEvent.OnSealed, ctx).Count, "敌方宿主不算");
            ctx.SealedHost = null;
            Assert.AreEqual(0, Collect(g, self, GameEvent.OnSealed, ctx).Count, "无宿主不算");
        }
        public void TestJZ026_WM092_检视消灭致因和当时朝向门禁()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("covert");
            var e = Trigger(EffectTiming.OnInspected); e.EventFaceDownOnly = true; e.EventCausedByEnemy = true;
            t.EffectDataList.Add(e); var self = JzWmFixture.Field(g, t);
            var ctx = new TriggerContext { SourceCard = self, ContextCard = self, EventWasFaceDown = true, CausePlayerId = 2 };
            Assert.AreEqual(1, Collect(g, self, GameEvent.OnInspected, ctx).Count, "当前已正面仍读事件快照");
            ctx.CausePlayerId = 1;
            Assert.AreEqual(0, Collect(g, self, GameEvent.OnInspected, ctx).Count, "自己检视不算敌方");
            ctx.CausePlayerId = 2; ctx.EventWasFaceDown = false;
            Assert.AreEqual(0, Collect(g, self, GameEvent.OnInspected, ctx).Count, "正面时被检视不算");
            e.Timing = EffectTiming.OnDestroyed; ctx.EventWasFaceDown = true;
            Assert.AreEqual(1, Collect(g, self, GameEvent.OnDestroyed, ctx).Count, "消灭复用同一门禁");
        }
        public void TestJZ001_横置发点只广播真实变化()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("watch");
            var e = Trigger(EffectTiming.OnTapped); e.EventCardRelation = "敌方";
            e.Actions.Add(new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "防御", "1", "自身" } });
            t.EffectDataList.Add(e); var self = JzWmFixture.Field(g, t);
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("enemy"), 2);
            enemy.SetTapped(true); JzWmFixture.Settle(g);
            Assert.AreEqual(21, self.CurrentDefense, "真实横置触发一次");
            enemy.SetTapped(true); JzWmFixture.Settle(g);
            Assert.AreEqual(21, self.CurrentDefense, "重复横置无事件");
        }
        public void TestWM069_只有本次参与者获得胜利段()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("shown");
            var e = Trigger(EffectTiming.OnSecretDuelWon); e.SecretDuelParticipantOnly = true;
            t.EffectDataList.Add(e); var self = JzWmFixture.Field(g, t);
            var ctx = new TriggerContext { TriggeringPlayerId = 1, SecretDuelShown = new List<CardInstance>() };
            Assert.AreEqual(0, Collect(g, self, GameEvent.OnSecretDuelWon, ctx).Count, "非本次展示牌不得触发");
            ctx.SecretDuelShown.Add(self);
            Assert.AreEqual(1, Collect(g, self, GameEvent.OnSecretDuelWon, ctx).Count, "参与者收集一次");
        }
    }

    public class JzWmContinuousPrimitiveTests : TestRunner
    {
        public void TestWM041_仅敌方声望被禁止且固有和后来授予均受约束()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("provider");
            t.EffectDataList.Add(new EffectData { Timing = EffectTiming.Continuous,
                DeniedKeyword = "声望", KeywordDenialScope = "敌方" });
            var source = JzWmFixture.Field(g, t);
            var famous = JzWmFixture.Probe("famous");
            famous.EffectDataList.Add(new EffectData { Timing = EffectTiming.Continuous,
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Keyword", Value = "声望" } } });
            var enemy = JzWmFixture.Field(g, famous, 2);
            var own = JzWmFixture.Field(g, famous);
            Assert.IsFalse(InherentKeywordRule.HasActiveInherentKeyword(enemy, "声望", g.EffectEngine), "固有声望也失效");
            enemy.Grant("Keyword", "声望");
            Assert.IsFalse(enemy.HasActiveKeyword("声望"), "新授予不能突破禁止");
            using (g.EffectEngine.BeginLegalityProjection())
            {
                Assert.IsFalse(g.EffectEngine.IsKeywordDenied(enemy, "屏障"));
                Assert.IsTrue(g.EffectEngine.IsKeywordDenied(enemy, "声望"));
                Assert.IsFalse(g.EffectEngine.IsKeywordDenied(own, "声望"));
            }
            Assert.IsTrue(InherentKeywordRule.HasActiveInherentKeyword(own, "声望", g.EffectEngine), "本方不受敌方禁令影响");
            g.ZoneManager.MoveToHand(source, 1);
            using (g.EffectEngine.BeginLegalityProjection())
                Assert.IsFalse(g.EffectEngine.IsKeywordDenied(enemy, "声望"), "下一次投影不沿用已离场来源");
            Assert.IsTrue(InherentKeywordRule.HasActiveInherentKeyword(enemy, "声望", g.EffectEngine), "提供者离场恢复");
        }
        public void TestWM012_已有群体筛选组合授予屏障并在回合末撤销()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("singer", "仙灵"));
            var fae = JzWmFixture.Field(g, JzWmFixture.Probe("fae", "仙灵"));
            var hunter = JzWmFixture.Field(g, JzWmFixture.Probe("hunter", "猎手"));
            var other = JzWmFixture.Field(g, JzWmFixture.Probe("other"));
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("enemy", "仙灵"), 2);
            var e = new EffectData { Timing = EffectTiming.CharacterActivated, Duration = "直到本回合结束",
                Target = new TargetSpec { Kind = TargetKind.Character, MassMode = MassMode.AllInArea, AllAreas = true,
                    NeedsSelection = false, Filter = "子类别:仙灵,猎手",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly } },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "目标" } } } };
            g.EffectEngine.ResolveEffect(e, source, null, source.ZoneDetailId);
            Assert.IsTrue(fae.HasGuard && hunter.HasGuard, "两个子类别均获得屏障");
            Assert.IsFalse(source.HasGuard || other.HasGuard || enemy.HasGuard, "排除来源、其他类别与敌方");
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.IsFalse(fae.HasGuard || hunter.HasGuard, "回合末撤销");
        }
        public void TestJZ017_双方光环按正向领域过滤且离场撤销()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("aura");
            t.EffectDataList.Add(new EffectData { EffectId = "aura", Timing = EffectTiming.Continuous,
                IsAura = true, AuraRelation = "双方", AuraFilterDomain = MagicDomain.Death, AuraLocalZoneOnly = true,
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 2 } } });
            var ownData = JzWmFixture.Probe("own"); ownData.MagicDomains.Add(MagicDomain.Death);
            var enemyData = JzWmFixture.Probe("enemy"); enemyData.MagicDomains.Add(MagicDomain.Death);
            var own = JzWmFixture.Field(g, ownData);
            var enemy = JzWmFixture.Field(g, enemyData, 2);
            var neutral = JzWmFixture.Field(g, JzWmFixture.Probe("non-domain"), 2);
            var source = JzWmFixture.Field(g, t);
            Assert.AreEqual(22, enemy.CurrentDefense, "双方包含敌方死领域角色");
            Assert.AreEqual(22, own.CurrentDefense, "本方死领域角色也包含");
            Assert.AreEqual(20, neutral.CurrentDefense, "正向领域排除非死领域");
            g.ZoneManager.MoveToHand(source, 1);
            Assert.AreEqual(20, enemy.CurrentDefense, "来源离场撤销跨方授予");
        }
        [Scenario("SCN-WM078-WIRING-B882EA80E2")]
        [Scenario("SCN-WM078-BOUNDARY-B882EA80E2")]
        [Scenario("SCN-R187-LOCK-AURA")]
        public void TestWM078_本地区敌方锁定或创伤包含暗藏者()
        {
            var g = JzWmFixture.Game();
            var self = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM078_mixueliequan"));
            int baseline = IconCountRule.CountOnCard(self, "黑眼");
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("enemy"), 2);
            var ally = JzWmFixture.Field(g, JzWmFixture.Probe("ally"));
            g.CardManager.AddCounter(ally, "锁定标志", 1);
            Assert.AreEqual(baseline, IconCountRule.CountOnCard(self, "黑眼"), "友方标志不满足");
            enemy.SetCovert(true);
            g.CardManager.AddCounter(enemy, "锁定标志", 1);
            Assert.AreEqual(baseline + 1, IconCountRule.CountOnCard(self, "黑眼"), "锁定暗藏者也满足");
            g.ZoneManager.MoveToArea(enemy, JzWmFixture.Area(g, 1), 2);
            Assert.AreEqual(baseline, IconCountRule.CountOnCard(self, "黑眼"), "别地区不算");
            var wounded = JzWmFixture.Field(g, JzWmFixture.Probe("wounded"), 2);
            g.CardManager.DealDamageToInstance(wounded, 1, isTrauma: true);
            Assert.AreEqual(baseline + 1, IconCountRule.CountOnCard(self, "黑眼"), "正面敌方创伤也满足");
            g.CardManager.RemoveCounter(wounded, CardInstance.TraumaMarkCounter, 1);
            Assert.AreEqual(baseline, IconCountRule.CountOnCard(self, "黑眼"), "移除最后一个有效标志时撤销");
            var child = g.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ072_daoheshenshetongzi"), 2);
            g.ZoneManager.AttachAndRegister(child, null, self.ZoneDetailId);
            g.CardManager.AddCounter(child, "锁定标志", 1);
            Assert.AreEqual(baseline + 1, IconCountRule.CountOnCard(self, "黑眼"), "同区敌方地区附属保留角色资格时也触发重算");
            g.CardManager.RemoveCounter(child, "锁定标志", 1);
            Assert.AreEqual(baseline, IconCountRule.CountOnCard(self, "黑眼"));
            child.SetCovert(true);
            g.CardManager.AddCounter(child, "锁定标志", 1);
            Assert.AreEqual(baseline + 1, IconCountRule.CountOnCard(self, "黑眼"), "同区敌方地区附属潜伏后仍算暗藏者");
            g.CardManager.RemoveCounter(child, "锁定标志", 1);
            Assert.AreEqual(baseline, IconCountRule.CountOnCard(self, "黑眼"));
        }
        public void TestJZ016_操控具名角色不把敌方或暗藏者算入()
        {
            var g = JzWmFixture.Game(); var self = JzWmFixture.Field(g, JzWmFixture.Probe("queen"));
            var e = new EffectData { PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.ControlsNamedCharacter, Param = "王" } };
            var t = JzWmFixture.Probe("king"); t.CardName = "王";
            var king = JzWmFixture.Field(g, t, 2);
            Assert.IsFalse(g.EffectEngine.EvaluatePrereq(self, e), "对手同名不算");
            g.ZoneManager.MoveToArea(king, JzWmFixture.Area(g), 1);
            Assert.IsTrue(g.EffectEngine.EvaluatePrereq(self, e), "本方具名角色满足");
            king.SetCovert(true);
            Assert.IsFalse(g.EffectEngine.EvaluatePrereq(self, e), "暗藏不提供正面卡名");
        }
        [Scenario("SCN-WM082-WIRING-8B25CE70D9")]
        [Scenario("SCN-WM082-BOUNDARY-8B25CE70D9")]
        public void TestWM082_禁止屏障不被重新授予绕过且来源离场恢复()
        {
            var g = JzWmFixture.Game();
            var source = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM082_luodandemilu"));
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("guard"), 2, 1);
            enemy.Grant("Keyword", "屏障"); enemy.SetGuard(true);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(enemy, 1), "禁止层盖过两种屏障通道");
            enemy.SuppressKeyword("屏障", false); enemy.Grant("Keyword", "屏障");
            Assert.IsFalse(enemy.HasActiveKeyword("屏障"), "Gain 解除普通失去也绕不过持续禁止");
            g.ZoneManager.MoveToHand(source, 1);
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(enemy, 1), "来源离场后原有屏障恢复");
        }
        public void TestWM073_算术表达式加一和非法值不静默归零()
        {
            var g = JzWmFixture.Game(); var self = JzWmFixture.Field(g, JzWmFixture.Probe("icons"));
            self.Grant("Attribute", "调查", 2);
            Assert.AreEqual(3, JzWmFixture.Count(g, self, "加算:1:计数:图标:黑眼,白眼:自身"), "图标和加1");
            Assert.AreEqual(0, JzWmFixture.Count(g, self, "乘算:2:计数:已毁灭地区"), "复用毁灭地区计数");
            var ctx = JzWmFixture.Context(g, self);
            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Fail,
                EffectValueResolver.Evaluate("加算:x:计数:图标:黑眼:自身", in ctx, out _, out _), "非法系数失败");
        }
    }
}
