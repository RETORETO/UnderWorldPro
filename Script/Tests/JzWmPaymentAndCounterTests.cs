using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    public class JzWmMultiSacrificeTests : TestRunner
    {
        private static CardInstance Spell(GameInitializer g, int count, int cost = 0)
        {
            var t = JzWmFixture.Probe("multi-cost"); t.CategoryFlag = CardCategory.Sorcery; t.Cost = cost;
            t.ExtraCost = new ExtraCostSpec { Kind = ExtraCostKind.SacrificeMany, SacrificeCount = count };
            t.EffectDataList.Add(new EffectData { Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false } });
            var card = g.CardManager.CreateCardInstance(t, 1); g.ZoneManager.MoveToHand(card, 1);
            g.TurnManager.PriorityPlayerId = 1; g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            return card;
        }
        private static bool Play(GameInitializer g, CardInstance card, params string[] ids)
            => g.TurnManager.PlayCard(1, card.UID, null, null, null, -1, null, new List<string>(ids));

        public void TestWM085_四张额外费用入栈前全部牺牲()
        {
            var g = JzWmFixture.Game(); var ids = new List<string>();
            for (int i = 0; i < 4; i++) ids.Add(JzWmFixture.Field(g, JzWmFixture.Probe("fodder" + i)).UID);
            var spell = Spell(g, 4);
            Assert.IsTrue(Play(g, spell, ids.ToArray()), "四个合法角色支付成功");
            foreach (var id in ids) Assert.AreEqual(CardZone.Graveyard, g.CardManager.GetInstance(id).CurrentZone, "入栈前已牺牲");
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone, "效果尚未结算");
        }
        public void TestWM085_少选重复越权费用不足均不误牺牲()
        {
            var g = JzWmFixture.Game(); var a = JzWmFixture.Field(g, JzWmFixture.Probe("a"));
            var b = JzWmFixture.Field(g, JzWmFixture.Probe("b"));
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("enemy"), 2);
            var spell = Spell(g, 2);
            Assert.IsFalse(Play(g, spell, a.UID), "少选拒绝");
            Assert.IsFalse(Play(g, spell, a.UID, a.UID), "重复拒绝");
            Assert.IsFalse(Play(g, spell, a.UID, enemy.UID), "敌方角色不是代价");
            spell.PlayerTemplate.Cost = 100;
            Assert.IsFalse(Play(g, spell, a.UID, b.UID), "费用不足先失败");
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "失败不误牺牲");
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone, "失败不误牺牲第二个");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "失败不入栈");
        }
        public void TestJZ020_JZ036_X可以为零且不牺牲暗藏者()
        {
            var g = JzWmFixture.Game(); var covert = JzWmFixture.Field(g, JzWmFixture.Probe("covert")); covert.SetCovert(true);
            var spell = Spell(g, 0);
            Assert.IsFalse(Play(g, spell, covert.UID), "角色代价不包含暗藏者");
            Assert.IsTrue(Play(g, spell), "X=0 可支付");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "暗藏者未被牺牲");
        }
    }

    public class JzWmDeathCounterTransferTests : TestRunner
    {
        private static EffectData Move(string from, string to) => new EffectData
        { Timing = EffectTiming.OnSorceryCast, Actions = new Array<EffectAction>
            { new EffectAction { Verb = ActionVerb.MoveAllCounters, Args = new Array<string> { from, to } } } };

        public void TestWM091_死亡快照只能被搬一次且保留只读死亡事实()
        {
            var g = JzWmFixture.Game(); var dead = JzWmFixture.Field(g, JzWmFixture.Probe("dead"));
            var vase = JzWmFixture.Field(g, JzWmFixture.Probe("vase"));
            g.CardManager.AddCounter(dead, "时间标志", 3);
            g.CardManager.ResolveDeath(dead, CardManager.DeathCause.Sacrifice);
            g.EffectEngine.TriggerContextCard = dead;
            g.EffectEngine.ResolveEffect(Move("触发卡死亡快照", "自身"), vase, null, "");
            Assert.AreEqual(3, vase.Counters["时间标志"], "从已复位墓地卡读取快照");
            g.EffectEngine.TriggerContextCard = dead;
            g.EffectEngine.ResolveEffect(Move("触发卡死亡快照", "自身"), vase, null, "");
            Assert.AreEqual(3, vase.Counters["时间标志"], "第二个触发不得复制标志");
            Assert.AreEqual(3, dead.CountersAtDeath["时间标志"], "其他死亡条件仍能读取死亡事实");
        }
        public void TestWM091_快照转移失败不消耗离开墓地再回来则失效()
        {
            var g = JzWmFixture.Game(); var dead = JzWmFixture.Field(g, JzWmFixture.Probe("dead"));
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("target"));
            g.CardManager.AddCounter(dead, "时间标志", 2); g.CardManager.ResolveDeath(dead, CardManager.DeathCause.Sacrifice);
            g.EffectEngine.ResolveEffect(Move("自身死亡快照", "目标"), dead, null, "");
            Assert.AreEqual(2, dead.MovableDeathCounters["时间标志"], "非法落点不消耗");
            g.ZoneManager.MoveToHand(dead, 1); g.ZoneManager.MoveToGraveyard(dead, 1);
            g.EffectEngine.ResolveEffect(Move("自身死亡快照", "目标"), dead, target, "");
            Assert.IsFalse(target.Counters.ContainsKey("时间标志"), "旧身份快照不得重用");
        }
    }
}
