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
    internal static class JzWmFixture
    {
        public static GameInitializer Game()
        {
            var g = new GameInitializer { DebugSeed = 20261112 };
            g.InitializeAll(); g.StartMatch(); g.PlayerActionService.SetupInitialAreas(2);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView()); return g;
        }
        public static PlayerCardData Probe(string id, params string[] subs)
        {
            var t = new PlayerCardData { UID = id, CardName = id, Defense = 20,
                CategoryFlag = CardCategory.Character, _effectsInjected = true };
            foreach (var s in subs) t.SubCategories.Add(s); return t;
        }
        public static string Area(GameInitializer g, int n = 0) => g.AreaManager.GetOrderedAreaUids()[n];
        public static CardInstance Field(GameInitializer g, PlayerCardData t, int pid = 1, int area = 0)
        {
            var c = g.CardManager.CreateCardInstance(t, pid);
            g.ZoneManager.MoveToArea(c, Area(g, area), pid); return c;
        }
        public static PlayerCardData Load(string pack, string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var t = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/{pack}/{uid}.tres");
            Assert.IsNotNull(t, uid); CardEffectFactory.EnsureEffects(t); return t;
        }
        public static EffectValueResolver.ValueContext Context(GameInitializer g, CardInstance c)
            => new EffectValueResolver.ValueContext { Source = c, CardManager = g.CardManager,
                ZoneManager = g.ZoneManager, PlayerManager = g.PlayerManager, AreaManager = g.AreaManager };
        public static int Count(GameInitializer g, CardInstance c, string expr)
        {
            var ctx = Context(g, c);
            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Ok,
                EffectValueResolver.Evaluate(expr, in ctx, out int n, out string reason), reason ?? expr); return n;
        }
        public static void Invoke(GameInitializer g, string method)
            => typeof(TurnManager).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(g.TurnManager, null);
        public static void Settle(GameInitializer g)
        {
            for (int i = 0; i < 40 && !g.StackManager.IsEmpty; i++) Invoke(g, "ResolveStackTop");
            Assert.IsTrue(g.StackManager.IsEmpty, "堆叠应清空");
        }
        public static bool Condition(GameInitializer g, CardInstance c, string predicate, string param)
            => g.EffectEngine.EvaluateCondition(predicate, c, null, param: param);
        public static CardInstance Asset(GameInitializer g, int pid, CardColor color, params MagicDomain[] domains)
        {
            var t = Probe("asset"); t.Colors = new Array<CardColor> { color }; t.MagicDomains = new Array<MagicDomain>(domains);
            var c = g.CardManager.CreateCardInstance(t, pid); g.ZoneManager.MoveToAsset(c, pid); return c;
        }
    }

    public class ScopedZoneCountTests : TestRunner
    {
        public void TestJZ069_本地区双方人类不含外地区与暗藏者()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("source", "人类"));
            JzWmFixture.Field(g, JzWmFixture.Probe("enemy", "人类"), 2);
            JzWmFixture.Field(g, JzWmFixture.Probe("far", "人类"), 1, 1);
            JzWmFixture.Field(g, JzWmFixture.Probe("covert", "人类")).SetCovert(true);
            Assert.AreEqual(2, JzWmFixture.Count(g, c, "计数:区域:争夺区:角色:双方:人类:本地区"), "双方含自身，外地区与暗藏者不计");
        }
        public void TestWM006_多类别为并集且排除自身()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("source", "互联网"));
            JzWmFixture.Field(g, JzWmFixture.Probe("double", "媒体", "工程师"));
            JzWmFixture.Field(g, JzWmFixture.Probe("far", "互联网"), 1, 1);
            JzWmFixture.Field(g, JzWmFixture.Probe("enemy", "媒体"), 2);
            Assert.AreEqual(2, JzWmFixture.Count(g, c, "计数:区域:争夺区:角色:自己:互联网,媒体,工程师:全部:排除自身"), "双类别只计一次，不算自身或对手");
        }
        public void Test区域计数_旧五六段仍按全场且零为合法值()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("a", "仙灵"));
            JzWmFixture.Field(g, JzWmFixture.Probe("b", "仙灵"), 1, 1);
            Assert.AreEqual(2, JzWmFixture.Count(g, c, "计数:区域:争夺区:角色:自己"), "旧五段全场");
            Assert.AreEqual(2, JzWmFixture.Count(g, c, "计数:区域:争夺区:角色:自己:仙灵"), "旧六段全场");
            Assert.AreEqual(0, JzWmFixture.Count(g, c, "计数:区域:争夺区:角色:自己:罪犯:本地区"), "确无对象是0");
        }
        public void Test区域计数_缺地区和拼错失败不能冒充全场或零()
        {
            var g = JzWmFixture.Game(); var c = g.CardManager.CreateCardInstance(JzWmFixture.Probe("source"), 1);
            var ctx = JzWmFixture.Context(g, c);
            foreach (var e in new[] { "计数:区域:争夺区:角色:自己:人类:本地区", "计数:区域:争夺区:角色:自己::拼错",
                "计数:区域:争夺区:角色:自己::全部:拼错", "计数:区域:争夺区:拼错:自己::全部", "计数:区域:争夺区:角色:自己:人类,:全部" })
                Assert.AreEqual(EffectValueResolver.ValueEvalResult.Fail, EffectValueResolver.Evaluate(e, in ctx, out _, out _), e);
        }
        public void TestWM060_目标和事件地区可作为范围()
        {
            var g = JzWmFixture.Game(); var c = g.CardManager.CreateCardInstance(JzWmFixture.Probe("dead"), 1);
            JzWmFixture.Field(g, JzWmFixture.Probe("local", "罪犯"), 1, 1);
            var ctx = JzWmFixture.Context(g, c); ctx.TargetAreaId = JzWmFixture.Area(g, 1);
            foreach (var range in new[] { "本地区", "目标地区" })
            {
                Assert.AreEqual(EffectValueResolver.ValueEvalResult.Ok,
                    EffectValueResolver.Evaluate("计数:区域:争夺区:角色:自己:罪犯:" + range, in ctx, out int n, out _), range);
                Assert.AreEqual(1, n, "只数携带的地区");
            }
        }
        /// <summary>B2-1：真实进场（`MoveToArea`）⇒ 遏制量按「本地区人类角色数」取，不是全场。</summary>
        [Scenario("SCN-JZ069-ENTER-REAL-CURB")]
        public void TestJZ069_真实进场按本地区数量遏制()
        {
            var g = JzWmFixture.Game(); g.AreaManager.AddPowerMark(JzWmFixture.Area(g), 2, 3);
            JzWmFixture.Field(g, JzWmFixture.Probe("human", "人类"));
            JzWmFixture.Field(g, JzWmFixture.Probe("far", "人类"), 1, 1);
            JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ069_shikongderenchao")); JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(JzWmFixture.Area(g), 2), "遏制2，不是全场3");
        }
    }

    public class AssetLoyaltyPredicateTests : TestRunner
    {
        public void TestWM004_三个黄是累计数量且横置仍供忠诚()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("source"));
            JzWmFixture.Asset(g, 1, CardColor.Yellow);
            Assert.IsFalse(JzWmFixture.Condition(g, c, "AssetLoyaltyAtLeast", "颜色:黄,3"), "一张不够三点");
            JzWmFixture.Asset(g, 1, CardColor.Yellow); JzWmFixture.Asset(g, 1, CardColor.Yellow).SetTapped(true);
            Assert.IsTrue(JzWmFixture.Condition(g, c, "AssetLoyaltyAtLeast", "颜色:黄,3"), "三张满足");
        }
        public void TestWM005_黄血须同时满足且只数本方()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("source"));
            JzWmFixture.Asset(g, 1, CardColor.Yellow); JzWmFixture.Asset(g, 2, CardColor.Red, MagicDomain.Blood);
            Assert.IsFalse(JzWmFixture.Condition(g, c, "AssetLoyaltyAtLeast", "颜色:黄,1;领域:血,1"), "对手血不计");
            JzWmFixture.Asset(g, 1, CardColor.Red, MagicDomain.Blood);
            Assert.IsTrue(JzWmFixture.Condition(g, c, "AssetLoyaltyAtLeast", "颜色:黄,1;领域:血,1"), "AND 两项成立");
        }
        public void TestWM005_同一资产可贡献颜色和领域()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("source"));
            JzWmFixture.Asset(g, 1, CardColor.Yellow, MagicDomain.Blood);
            Assert.IsTrue(JzWmFixture.Condition(g, c, "AssetLoyaltyAtLeast", "颜色:黄,1;领域:鲜血,1"), "沿用既有忠诚规则");
        }
        public void Test资产忠诚_空来源和非法参数不成立()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("source"));
            foreach (var p in new[] { "", "颜色:拼错,1", "领域:拼错,1", "颜色:黄,-1", "颜色:黄,1;", "颜色:黄,拼错" })
                Assert.IsFalse(JzWmFixture.Condition(g, c, "AssetLoyaltyAtLeast", p), p);
            Assert.IsFalse(JzWmFixture.Condition(g, null, "AssetLoyaltyAtLeast", "颜色:黄,0"), "空来源不能白过");
        }
    }
    public class CardMarkerEqualsTests : TestRunner
    {
        public void TestWM034_精确零与至少不同且不混其他标志()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("source"));
            Assert.IsTrue(JzWmFixture.Condition(g, c, "CardMarkerEquals", "时间标志,0"), "未放置是0");
            g.CardManager.AddCounter(c, "锁定标志", 1);
            Assert.IsTrue(JzWmFixture.Condition(g, c, "CardMarkerEquals", "时间标志,0"), "不混其他标志");
            g.CardManager.AddCounter(c, "时间标志", 2);
            Assert.IsFalse(JzWmFixture.Condition(g, c, "CardMarkerEquals", "时间标志,0"), "2不等于0");
            Assert.IsFalse(JzWmFixture.Condition(g, c, "CardMarkerEquals", "时间标志,1"), "2也不等于1");
        }
        public void Test标志精确数量_空来源和非法参数不成立()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("source"));
            foreach (var p in new[] { "", ",0", "时间标志,-1", "时间标志,拼错" })
                Assert.IsFalse(JzWmFixture.Condition(g, c, "CardMarkerEquals", p), p);
            Assert.IsFalse(JzWmFixture.Condition(g, null, "CardMarkerEquals", "时间标志,0"), "空来源不能当0");
        }
        public void TestWM034_真实准备步骤在归零后强制牺牲()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM034_xiaoshidewuerde"));
            JzWmFixture.Settle(g); JzWmFixture.Invoke(g, "DoPrepare"); JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone, "有时间标志留场");
            g.CardManager.RemoveCounter(c, "时间标志", 1); JzWmFixture.Invoke(g, "DoPrepare"); JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, c.CurrentZone, "归零后准备步骤牺牲");
        }
    }
    public class CouncilOrganizationNotTests : TestRunner
    {
        public void TestJZ018_否定条件与原正向判断互补()
        {
            var g = JzWmFixture.Game(); var c = g.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ018_dongjiangjun"), 1);
            string org = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0].CouncilTemplate.Organization;
            Assert.IsFalse(JzWmFixture.Condition(g, c, "秘社组织不是", org), "同组织不成立");
            Assert.IsTrue(JzWmFixture.Condition(g, c, "秘社组织不是", "其他组织"), "组织不同成立");
            Assert.IsTrue(JzWmFixture.Condition(g, c, "秘社组织", org), "旧正向路径保留");
        }
        public void Test秘社组织否定_缺秘社或参数不成立()
        {
            var g = JzWmFixture.Game(); var c = g.CardManager.CreateCardInstance(JzWmFixture.Probe("source"), 1);
            var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            var noOrg = (CouncilCardData)council.CouncilTemplate.Duplicate(); noOrg.Organization = "";
            council.ApplyTransform(noOrg);
            Assert.IsFalse(JzWmFixture.Condition(g, c, "秘社组织不是", "凛冬王廷"), "缺组织数据同样不能取反为真");
            g.ZoneManager.MoveToGraveyard(council, 1);
            Assert.IsFalse(JzWmFixture.Condition(g, c, "秘社组织不是", "凛冬王廷"), "缺数据不能取反为真");
            Assert.IsFalse(JzWmFixture.Condition(g, c, "秘社组织不是", ""), "空参数不成立");
        }
    }
}
