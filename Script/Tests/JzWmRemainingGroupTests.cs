using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    internal sealed class JzWmChoiceGateway : IInputGateway
    {
        public Func<ChoiceRequest, ChoiceResult> Choose;
        public List<ChoiceRequest> Seen = new();
        public Task<ChoiceResult> RequestChoice(int player, ChoiceRequest req)
        { Seen.Add(req); return Task.FromResult(Choose(req)); }
    }

    public class JzWmGroupPrimitiveTests : TestRunner
    {
        internal static void Run(GameInitializer g, CardInstance source, ActionVerb verb, string[] args = null,
            CardInstance target = null, string area = "")
            => g.EffectEngine.ResolveEffect(new EffectData { Timing = EffectTiming.CharacterActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = verb, Args = new Array<string>(args ?? System.Array.Empty<string>()) } } }, source, target, area);

        public void TestJZ025_JZ067_随机手牌只移动一张并展示置顶()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("caster"));
            var before = g.ZoneManager.GetZoneCards(CardZone.Hand, 2).ToList();
            Run(g, source, ActionVerb.RandomHandDisposition, new[] { "对手", "展示置顶" });
            Assert.AreEqual(before.Count - 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count, "恰好一张离手");
            Assert.IsTrue(before.Contains(g.TurnManager.GetDeckOf(2)[0]), "随机那张置于牌库顶");
            int count = g.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count;
            Run(g, source, ActionVerb.RandomHandDisposition, new[] { "对手", "封印自身" });
            Assert.AreEqual(count - 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count, "封印也只移动一张");
            Assert.AreEqual(1, source.SealedCards.Count, "随机手牌真正封印到来源");
        }
        public void TestJZ026_最低费同费用随机不命中其他地区或高费用()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("snake"));
            var low = JzWmFixture.Probe("low"); low.Cost = 1;
            var high = JzWmFixture.Probe("high"); high.Cost = 5;
            var a = JzWmFixture.Field(g, low, 2); var b = JzWmFixture.Field(g, low, 2);
            var c = JzWmFixture.Field(g, high, 2); var far = JzWmFixture.Field(g, JzWmFixture.Probe("far"), 2, 1);
            Run(g, source, ActionVerb.RandomDestroyLowestCost, area: source.ZoneDetailId);
            Assert.AreEqual(1, new[] { a, b }.Count(x => x.CurrentZone == CardZone.Graveyard), "两个最低费只消灭一个");
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone, "高费不进入随机池");
            Assert.AreEqual(CardZone.AreaZone, far.CurrentZone, "外地区零费也不进入池");
        }
        public void TestJZ035_先整批牺牲再回原地区且暗藏者不加入()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("caster"));
            var a = JzWmFixture.Field(g, JzWmFixture.Probe("host-a", "宿主"));
            var b = JzWmFixture.Field(g, JzWmFixture.Probe("host-b", "宿主"), 1, 1);
            var hidden = JzWmFixture.Field(g, JzWmFixture.Probe("hidden", "宿主")); hidden.SetCovert(true);
            var seen = new List<string>(); g.CardManager.OnCardDied += c => seen.Add(c.UID);
            int version = a.VersionId; string areaB = b.ZoneDetailId;
            Run(g, source, ActionVerb.SacrificeAndReturnGroup, new[] { "子类别:宿主" });
            Assert.AreEqual(2, seen.Count, "两个正面宿主都发生死亡");
            Assert.AreEqual(source.ZoneDetailId, a.ZoneDetailId, "第一个回原地区");
            Assert.AreEqual(areaB, b.ZoneDetailId, "第二个回其自己的原地区");
            Assert.IsTrue(a.VersionId > version && a.CurrentZone == CardZone.AreaZone, "是离场后回场");
            Assert.IsTrue(hidden.IsCovert && !seen.Contains(hidden.UID), "暗藏者不按宿主角色牺牲");
        }
        public void TestWM070_搬走印刷图标且到期精确还原()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("collector"));
            var t = JzWmFixture.Probe("printed"); t.Power = 2; t.FirstStrikePower = 3;
            var target = JzWmFixture.Field(g, t, 2);
            Run(g, source, ActionVerb.TransferIconsUntilTurnEnd, new[] { "黑星,白星" }, target);
            Assert.AreEqual(0, IconCountRule.CountOnCard(target, "黑星,白星"), "印刷图标也被搬走");
            Assert.AreEqual(5, IconCountRule.CountOnCard(source, "黑星,白星"), "来源收到实际5个");
            target.Grant("Attribute", "势力", 1);
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(6, IconCountRule.CountOnCard(target, "黑星,白星"), "到期恢复5，保留另授1");
            Assert.AreEqual(0, IconCountRule.CountOnCard(source, "黑星,白星"), "来源收到的5到期撤销");
        }
        public void TestWM070_离场再回来不会被旧搬移到期扣除新授予()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("collector"));
            var t = JzWmFixture.Probe("printed"); t.Power = 2;
            var target = JzWmFixture.Field(g, t, 2);
            Run(g, source, ActionVerb.TransferIconsUntilTurnEnd, new[] { "黑星" }, target);
            g.ZoneManager.MoveToHand(source, 1); g.ZoneManager.MoveToArea(source, JzWmFixture.Area(g), 1);
            source.Grant("Attribute", "势力", 4);
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(4, IconCountRule.CountOnCard(source, "黑星"), "旧到期记录不碰新状态");
        }
        public void TestWM025_WM032_每个合格地区只放一枚()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("caster"));
            JzWmFixture.Field(g, JzWmFixture.Probe("vampire1", "吸血鬼")); JzWmFixture.Field(g, JzWmFixture.Probe("vampire2", "吸血鬼"));
            string area = source.ZoneDetailId; int before = g.AreaManager.GetPowerMark(area, 1);
            Run(g, source, ActionVerb.PlacePowerInMatchingAreas, new[] { "子类别:吸血鬼" });
            Assert.AreEqual(before + 1, g.AreaManager.GetPowerMark(area, 1), "两吸血鬼仍只一枚");
            string far = JzWmFixture.Area(g, 1); g.AreaManager.AddDestroyMark(far);
            int farBefore = g.AreaManager.GetPowerMark(far, 1);
            Run(g, source, ActionVerb.PlacePowerInMatchingAreas, new[] { "已毁灭" });
            Assert.AreEqual(farBefore + 1, g.AreaManager.GetPowerMark(far, 1), "按地区毁灭状态放标志");
        }
        public void TestJZ006_回手包含暗藏者并清时间毁灭但保留势力()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("caster"));
            string area = source.ZoneDetailId; var hidden = JzWmFixture.Field(g, JzWmFixture.Probe("hidden"), 2); hidden.SetCovert(true);
            var land = g.AreaManager.GetAreaInstance(area); g.CardManager.AddCounter(land, "时间标志", 2);
            g.AreaManager.AddDestroyMark(area); g.AreaManager.AddPowerMark(area, 1, 3);
            Run(g, source, ActionVerb.BounceAreaAndClearMarkers, area: area);
            Assert.AreEqual(CardZone.Hand, hidden.CurrentZone, "暗藏者回手");
            Assert.AreEqual(CardZone.Hand, source.CurrentZone, "群体包含角色来源自身");
            Assert.IsFalse(g.AreaManager.IsAreaDestroyed(area), "移除毁灭标志");
            Assert.IsFalse(land.Counters.ContainsKey("时间标志"), "移除时间标志");
            Assert.AreEqual(3, g.AreaManager.GetPowerMark(area, 1), "势力账本保留");
        }
        public void TestJZ033_只收集毁灭地区角色()
        {
            var g = JzWmFixture.Game(); var a = JzWmFixture.Field(g, JzWmFixture.Probe("source"));
            var b = JzWmFixture.Field(g, JzWmFixture.Probe("far"), 2, 1); g.AreaManager.AddDestroyMark(b.ZoneDetailId);
            var e = new EffectData { Target = new TargetSpec { Kind = TargetKind.Character, MassMode = MassMode.AllInArea,
                AllAreas = true, AreaMustBeDestroyed = true, CanTargetSelf = true } };
            var pool = MassTargetPool.Collect(e, a, "", g.ZoneManager, g.CardManager, g.PlayerManager, am: g.AreaManager);
            Assert.IsTrue(pool.Contains(b) && !pool.Contains(a), "毁灭地区筛选独立于角色筛选");
        }
    }
}
