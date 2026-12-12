using System;
using System.Linq;
using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    public class ActualAbilityIconFilterTests : TestRunner
    {
        public void Test运行期属性授予与减至零按实际数量判定()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("runtime-eye"));
            c.Grant("Attribute", "调查", 2);
            Assert.IsTrue(DeckSearchFilter.Matches("实际图标:黑眼,白眼", c), "仅运行期属性也能入池");
            c.Grant("Attribute", "调查", -2);
            Assert.IsFalse(DeckSearchFilter.Matches("实际图标:黑眼,白眼", c), "归零后移出池");
            var t = JzWmFixture.Probe("printed-eye"); t.Investigation = 2;
            var printed = JzWmFixture.Field(g, t); printed.Grant("Attribute", "调查", -2);
            Assert.IsFalse(DeckSearchFilter.Matches("实际图标:黑眼,白眼", printed), "不能再凭旧印刷值入池");
        }
        public void Test非法参数拒绝且支持既有否定筛选()
        {
            var g = JzWmFixture.Game(); var c = JzWmFixture.Field(g, JzWmFixture.Probe("no-eye"));
            Assert.IsTrue(DeckSearchFilter.Matches("!实际图标:黑眼,白眼", c), "有效字段支持否定");
            Assert.IsFalse(DeckSearchFilter.Matches("实际图标:未知", c), "未知图标不匹配");
            Assert.IsFalse(DeckSearchFilter.Matches("!实际图标:未知", c), "未知图标不能被否定反成全匹配");
            Assert.IsFalse(DeckSearchFilter.Matches("实际图标:", c), "空列表不匹配");
            c.Grant("Attribute", "调查", -2); c.Grant("Attribute", "先手调查", 2);
            Assert.IsTrue(DeckSearchFilter.Matches("实际图标:黑眼,白眼", c), "列表为逐项OR，不用负修正抵消另一种正图标");
        }
    }

    public class JzWmCardWiringTests : TestRunner
    {
        private static readonly System.Collections.Generic.Dictionary<string,string> Ids = new()
        { ["JZ006"]="shikonglangchao", ["JZ025"]="kadinalieshazhe", ["JZ026"]="xiuzhongduwu",
          ["JZ035"]="siweiyanmie", ["JZ037"]="zhongyan", ["JZ073"]="daozushen", ["WM038"]="xintulaoyin",
          ["WM073"]="shenyuandehuhuan", ["WM085"]="maoshidezhaohuan", ["WM087"]="gaoyangzhixue", ["WM091"]="guandingbaoping" };
        internal static PlayerCardData Load(string code) => JzWmFixture.Load(code.Substring(0,2), code+"_"+Ids[code]);
        private static EffectData Effect(CardInstance card, string id)
            => card.EffectiveEffects.First(e => e.EffectId == id);
        private static CardInstance Spell(GameInitializer g, string code)
        {
            var c=g.CardManager.CreateCardInstance(Load(code),1); g.ZoneManager.MoveToHand(c,1);
            foreach(var req in c.PlayerTemplate.ColorLoyaltyRequirements)
                for(int i=0;i<req.Amount;i++) JzWmFixture.Asset(g,1,req.Color);
            foreach(var req in c.PlayerTemplate.DomainLoyaltyRequirements)
                for(int i=0;i<req.Amount;i++) JzWmFixture.Asset(g,1,(CardColor)0,req.Domain);
            g.PlayerManager.GrantTemporaryMana(1,20);
            g.TurnManager.CurrentPhase=TurnManager.TurnPhase.ActionFirst;g.TurnManager.PriorityPlayerId=1;
            return c;
        }
        private static void Cast(GameInitializer g, CardInstance spell, string area=null)
        { Assert.IsTrue(g.TurnManager.PlayCard(1,spell.UID,area,null),"真实卡打出成功");JzWmFixture.Settle(g); }

        [Scenario("SCN-JZ038-DEATH-BATCH-PROVIDER")]
        public void TestJZ038_终焉同批消灭雕像和宿主仍保留额外死亡触发()
        {
            foreach (bool sameOperation in new[] { true, false })
            {
                var game = JzWmFixture.Game();
                var statue = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ038"), 1);
                game.ZoneManager.AttachAndRegister(statue, game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
                var friendly = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ031"));
                var enemy = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ031"), 2);
                if (!sameOperation) game.CardManager.DestroyInstance(statue, 2);
                var order = new ChoiceProbe(null, game.EffectEngine)
                {
                    Answer = request => new Script.Net.ChoiceResult
                    {
                        RequestId = request.RequestId,
                        SelectedIndices = Enumerable.Range(0, request.OptionUids.Count).ToList(),
                    },
                };
                game.SetInputGateway(order);

                var spell = Spell(game, "JZ037");
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID));
                JzWmFixture.Invoke(game, "ResolveStackTop");

                Assert.AreEqual(CardZone.Graveyard, statue.CurrentZone);
                Assert.AreEqual(CardZone.Graveyard, friendly.CurrentZone);
                Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone);
                Assert.AreEqual(sameOperation ? 2 : 1, game.StackManager.Entries.Count(e => e.SourceCardUid == friendly.UID),
                    "仅同一原子操作保留雕像离场前的额外触发资格");
                Assert.AreEqual(1, game.StackManager.Entries.Count(e => e.SourceCardUid == enemy.UID), "敌方宿主只触发一次");
                var firstWindow = order.Records.First(r => r.Kind == Script.Net.ChoiceRequest.Kind.SelectTriggerOrder
                    && r.PlayerId == 1);
                Assert.AreEqual(sameOperation ? 2 : 1, firstWindow.OptionCount, "本方首个排序窗口必须能看到本批所有条目");
                JzWmFixture.Settle(game);
            }
        }

        [Scenario("SCN-JZ006-BOUNCE-AREA")]
        public void TestJZ006_真实打出清地区指示物并保留势力()
        {
            var g=JzWmFixture.Game();string area=JzWmFixture.Area(g);
            var a=JzWmFixture.Field(g,JzWmFixture.Probe("a"));
            var b=JzWmFixture.Field(g,JzWmFixture.Probe("b"),2);b.SetCovert(true);
            g.AreaManager.AddDestroyMark(area);g.CardManager.AddCounter(g.AreaManager.GetAreaInstance(area),"时间标志",2);
            g.AreaManager.AddPowerMark(area,1,3);Cast(g,Spell(g,"JZ006"),area);
            Assert.AreEqual(CardZone.Hand,a.CurrentZone,"正面角色回手");Assert.AreEqual(CardZone.Hand,b.CurrentZone,"暗藏者回手");
            Assert.IsFalse(g.AreaManager.IsAreaDestroyed(area),"移除毁灭");
            Assert.AreEqual(3,g.AreaManager.GetPowerMark(area,1),"保留势力");
        }

        [Scenario("SCN-JZ006-AREA-ATTACHED-CHARACTER")]
        public void TestJZ006_地区双类别角色回手且普通附属保留()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game);
            var dual = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 2);
            var ordinary = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ004"), 2);
            game.ZoneManager.AttachAndRegister(dual, null, area);
            game.ZoneManager.AttachAndRegister(ordinary, null, area);
            Cast(game, Spell(game, "JZ006"), area);
            Assert.AreEqual(CardZone.Hand, dual.CurrentZone);
            Assert.IsTrue(game.CardManager.GetHandCardsByOwner(2).Contains(dual));
            Assert.AreEqual(CardZone.AttachedZone, ordinary.CurrentZone);
        }

        [Scenario("SCN-JZ006-EMPTY-OR-TOKEN-BOUNCE")]
        public void TestJZ006_空地区和指示物离场都能完成回手段()
        {
            foreach (bool withToken in new[] { false, true })
            {
                var game = JzWmFixture.Game();
                string area = JzWmFixture.Area(game);
                var token = withToken
                    ? JzWmFixture.Field(game, JzWmFixture.Load("TK", "TK001_xingshi"), 2) : null;
                game.AreaManager.AddDestroyMark(area);
                game.CardManager.AddCounter(game.AreaManager.GetAreaInstance(area), "时间标志", 2);
                Cast(game, Spell(game, "JZ006"), area);
                if (token != null) Assert.AreEqual(CardZone.Exiled, token.CurrentZone);
                Assert.IsFalse(game.AreaManager.IsAreaDestroyed(area));
                Assert.IsFalse(game.AreaManager.GetAreaInstance(area).Counters.ContainsKey("时间标志"));
            }
        }

        [Scenario("SCN-JZ006-COVERT-AREA-ATTACHMENT")]
        public void TestJZ006_场上双类别牌潜伏后仍属于回手集合()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game);
            var covert = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 2);
            game.ZoneManager.AttachAndRegister(covert, null, area);
            covert.SetCovert(true);
            Assert.IsTrue(covert.IsCovert);
            Cast(game, Spell(game, "JZ006"), area);
            Assert.AreEqual(CardZone.Hand, covert.CurrentZone, "地区上的暗藏者都应按卡文回手");
        }

        [Scenario("SCN-JZ006-PARTIAL-BOUNCE-BLOCKS-CLEAR")]
        public void TestJZ006_迁区过程中剩余角色离场则不清地区标志()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game);
            var first = JzWmFixture.Field(game, JzWmFixture.Probe("first-return"));
            var displaced = JzWmFixture.Field(game, JzWmFixture.Probe("displaced-during-return"));
            var areaCard = game.AreaManager.GetAreaInstance(area);
            game.CardManager.AddCounter(areaCard, "时间标志", 2);
            // 注入迁区失败：真实迁区回调期间另一对象离场，留下原集合的部分完成。
            void RemoveNext(CardInstance card, CardZone zone, int _, string __)
            {
                if (card == first && zone == CardZone.Hand)
                    game.CardManager.DestroyInstance(displaced);
            }
            game.ZoneManager.OnCardMoved += RemoveNext;
            try
            {
                Cast(game, Spell(game, "JZ006"), area);
            }
            finally
            {
                game.ZoneManager.OnCardMoved -= RemoveNext;
            }
            Assert.AreEqual(CardZone.Hand, first.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, displaced.CurrentZone);
            Assert.AreEqual(2, areaCard.Counters["时间标志"], "部分完成不得继续清除标志");
        }
        public void TestJZ025_目标玩家手牌随机封印到真实来源()
        {
            var g=JzWmFixture.Game();var source=JzWmFixture.Field(g,Load("JZ025"));JzWmFixture.Settle(g);
            int before=g.CardManager.GetHandCardsByOwner(2).Count;
            g.EffectEngine.ResolveEffect(Effect(source,"JZ025_1_RandomSeal"),source,null,source.ZoneDetailId,-1,-1,-1,null,-1,2);
            Assert.AreEqual(before-1,g.CardManager.GetHandCardsByOwner(2).Count,"选择的是敌方玩家");
            Assert.IsTrue(source.SealedCards.Any(c=>c.OwnerId==2),"封印宿主是卡迪纳猎杀者");
        }
        [Scenario("SCN-JZ026-INSPECT-DESTROY")]
        public void TestJZ026_敌方秘密检视按蓝色资产和本地区最低费结算()
        {
            var g=JzWmFixture.Game();var source=JzWmFixture.Field(g,Load("JZ026"));source.SetCovert(true);
            JzWmFixture.Asset(g,1,CardColor.Blue);JzWmFixture.Asset(g,1,CardColor.Blue);
            var lowData=JzWmFixture.Probe("low");lowData.Cost=1;
            var highData=JzWmFixture.Probe("high");highData.Cost=5;
            var low=JzWmFixture.Field(g,lowData,2);var high=JzWmFixture.Field(g,highData,2);
            g.TurnManager.EmitPoints.CardAction(GameEvent.OnInspected,source,2);JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard,low.CurrentZone,"最低费用敌方被消灭");
            Assert.AreEqual(CardZone.AreaZone,high.CurrentZone,"高费不误伤");
        }

        [Scenario("SCN-JZ026-LOWEST-COST-DUAL-ROLE")]
        public void TestJZ026_最低印刷费用角色包括正面地区双类别牌()
        {
            var game = JzWmFixture.Game();
            var poison = JzWmFixture.Field(game, Load("JZ026"));
            poison.SetCovert(true);
            JzWmFixture.Asset(game, 1, CardColor.Blue);
            JzWmFixture.Asset(game, 1, CardColor.Blue);
            var cheap = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 2);
            game.ZoneManager.AttachAndRegister(cheap, null, poison.ZoneDetailId);
            var high = JzWmFixture.Probe("cost-5");
            high.Cost = 5;
            var other = JzWmFixture.Field(game, high, 2);
            game.CardManager.DestroyInstance(poison, 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, cheap.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, other.CurrentZone);
        }

        [Scenario("SCN-JZ026-BLUE-AT-TRIGGER")]
        public void TestJZ026_真实检视和消灭均只在发动时要求双蓝()
        {
            foreach (bool inspected in new[] { true, false })
            foreach (bool doubleBlue in new[] { true, false })
            {
                var game = JzWmFixture.Game();
                var poison = JzWmFixture.Field(game, Load("JZ026"));
                poison.SetCovert(true);
                var blue = JzWmFixture.Asset(game, 1, CardColor.Blue);
                if (doubleBlue) JzWmFixture.Asset(game, 1, CardColor.Blue);
                var local = JzWmFixture.Field(game, JzWmFixture.Probe("local"), 2);
                var remote = JzWmFixture.Field(game, JzWmFixture.Probe("remote"), 2, 1);
                game.TurnManager.FirstPlayerId = 2;
                game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
                game.TurnManager.PriorityPlayerId = 2;

                if (inspected)
                {
                    var reader = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ046"), 2);
                    game.ZoneManager.AttachAndRegister(reader, null, poison.ZoneDetailId);
                    Assert.IsTrue(game.EffectEngine.ActivateAbility(reader, reader.EffectiveEffects.Single(), poison));
                }
                else
                {
                    var torture = BtFixture.Hand(game, "LC028_xingxun", 2);
                    game.PlayerManager.GrantTemporaryMana(2, 10);
                    Assert.IsTrue(game.TurnManager.PlayCard(2, torture.UID, targetCardUid: poison.UID));
                }
                JzWmFixture.Invoke(game, "ResolveStackTop");

                if (doubleBlue)
                {
                    string effectId = inspected ? "JZ026_3_Inspected" : "JZ026_3_Destroyed";
                    Assert.AreEqual(poison.UID, game.StackManager.Top?.SourceCardUid);
                    Assert.AreEqual(effectId, game.StackManager.Top?.EffectDataEffect?.EffectId);
                    var clerk = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("XQ023"), 1, 1);
                    game.PlayerManager.GrantTemporaryMana(1, 10);
                    game.TurnManager.PriorityPlayerId = 1;
                    Assert.IsTrue(game.EffectEngine.ActivateAbility(clerk, clerk.EffectiveEffects.Single(e =>
                        e.EffectId == "XQ023_1_BounceFriendlyAssetThenBecomeAsset"), blue));
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.AreEqual(CardZone.Hand, blue.CurrentZone, "响应令蓝色资产回手");
                    Assert.IsFalse(JzWmFixture.Condition(game, poison, "AssetLoyaltyAtLeast", "颜色:蓝,2"));
                }
                else
                {
                    Assert.IsTrue(game.StackManager.IsEmpty, "事发时只有一蓝没有触发");
                    JzWmFixture.Asset(game, 1, CardColor.Blue);
                }

                JzWmFixture.Settle(game);
                Assert.AreEqual(doubleBlue ? CardZone.Graveyard : CardZone.AreaZone, local.CurrentZone,
                    inspected ? "检视触发" : "消灭触发");
                Assert.AreEqual(CardZone.AreaZone, remote.CurrentZone, "只消灭事件地区内的角色");
            }
        }

        public void TestJZ026_缺蓝色资产不消灭且敌方消灭入口也有接线()
        {
            var g=JzWmFixture.Game();var source=JzWmFixture.Field(g,Load("JZ026"));source.SetCovert(true);
            var enemy=JzWmFixture.Field(g,JzWmFixture.Probe("enemy"),2);
            g.CardManager.DestroyInstance(source,2);JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone,enemy.CurrentZone,"蓝蓝条件未满足");
            Assert.IsNotNull(Effect(source,"JZ026_3_Destroyed"),"消灭也声明独立入口");
        }
        public void TestJZ026_消灭后仍按事件地区快照处理且不会消灭外地区角色()
        {
            var g=JzWmFixture.Game();var source=JzWmFixture.Field(g,Load("JZ026"));source.SetCovert(true);
            JzWmFixture.Asset(g,1,CardColor.Blue);JzWmFixture.Asset(g,1,CardColor.Blue);
            var local=JzWmFixture.Field(g,JzWmFixture.Probe("local"),2);
            var far=JzWmFixture.Field(g,JzWmFixture.Probe("far"),2,1);
            g.CardManager.DestroyInstance(source,2);JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard,source.CurrentZone,"来源已离场");
            Assert.AreEqual(CardZone.Graveyard,local.CurrentZone,"仍在来源死亡地区执行");
            Assert.AreEqual(CardZone.AreaZone,far.CurrentZone,"不得丢失地区后扩大成全场");
        }
        public void TestJZ035_真实打出牺牲宿主并按原地区回场()
        {
            var g=JzWmFixture.Game();var a=JzWmFixture.Field(g,JzWmFixture.Probe("host-a","宿主"));
            var b=JzWmFixture.Field(g,JzWmFixture.Probe("host-b","宿主"),1,1);string areaB=b.ZoneDetailId;
            var other=JzWmFixture.Field(g,JzWmFixture.Probe("non-host"));int deaths=0;g.CardManager.OnCardDied+=_=>deaths++;
            Cast(g,Spell(g,"JZ035"));Assert.AreEqual(2,deaths,"两张宿主产生死亡");
            Assert.AreEqual(CardZone.AreaZone,a.CurrentZone,"回场");Assert.AreEqual(areaB,b.ZoneDetailId,"回各自原地区");
            Assert.AreEqual(CardZone.AreaZone,other.CurrentZone,"其他角色不牺牲");
        }

        [Scenario("SCN-JZ035-SEIZED-HOST-RETURNS-TO-OWNER")]
        public void TestJZ035_被夺控宿主由施术者牺牲并回到拥有者的原地区()
        {
            var game = BtFixture.Game();
            var seizedHost = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ031"), 2);
            var ownHost = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ031"), 1, 1);
            string seizedArea = seizedHost.ZoneDetailId;
            string ownArea = ownHost.ZoneDetailId;
            JzRemainderCardTests.StackHadassahControl(game, seizedHost);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, seizedHost.ControllerId);
            Assert.AreEqual(2, seizedHost.OwnerId);
            Assert.IsTrue(seizedHost.HasSubCategory("奴仆"));

            var deaths = new List<string>();
            game.CardManager.OnCardDied += card => deaths.Add(card.UID);
            Cast(game, Spell(game, "JZ035"));

            Assert.AreEqual(2, deaths.Count);
            Assert.IsTrue(deaths.Contains(seizedHost.UID));
            Assert.IsTrue(deaths.Contains(ownHost.UID));
            Assert.AreEqual(CardZone.AreaZone, seizedHost.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, ownHost.CurrentZone);
            Assert.AreEqual(seizedArea, seizedHost.ZoneDetailId);
            Assert.AreEqual(ownArea, ownHost.ZoneDetailId);
            Assert.AreEqual(2, seizedHost.ControllerId);
            Assert.AreEqual(2, seizedHost.OwnerId);
            Assert.AreEqual(1, ownHost.ControllerId);
            Assert.IsFalse(seizedHost.HasSubCategory("奴仆"));
        }

        [Scenario("SCN-JZ035-PARTIAL-SACRIFICE-BLOCKS-RETURN")]
        public void TestJZ035_部分宿主未实际牺牲则不执行回场段()
        {
            var game = JzWmFixture.Game();
            var first = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ031"));
            var protectedHost = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ060"), 1, 1);
            game.CardManager.DeathPreventer = (card, cause) =>
                card == protectedHost && cause == CardManager.DeathCause.Sacrifice;

            var spell = Spell(game, "JZ035");
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID));
            JzWmFixture.Invoke(game, "ResolveStackTop");

            Assert.AreEqual(CardZone.AreaZone, protectedHost.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, first.CurrentZone, "前段只完成一部分，墓地中的角色保持原区");
        }
        [Scenario("SCN-JZ073-DENY-BARRIER")]
        public void TestJZ073_真实发动横置支付并只禁止本地区屏障()
        {
            var g=JzWmFixture.Game();string area=JzWmFixture.Area(g);g.AreaManager.AddPowerMark(area,1,3);
            var source=g.CardManager.CreateCardInstance(Load("JZ073"),1);
            g.ZoneManager.AttachAndRegister(source,null,area);
            var local=JzWmFixture.Field(g,JzWmFixture.Probe("guard"),2);local.SetGuard(true);
            var far=JzWmFixture.Field(g,JzWmFixture.Probe("far"),2,1);far.SetGuard(true);
            g.PlayerManager.GrantTemporaryMana(1,5);g.TurnManager.PriorityPlayerId=1;g.TurnManager.CurrentPhase=TurnManager.TurnPhase.ActionFirst;
            Assert.IsTrue(g.PlayerActionService.ActivateAbility(source,Effect(source,"JZ073_3_DenyBarrier"),null),"支付1并横置");
            Assert.IsTrue(source.IsTapped,"费用入栈前支付");JzWmFixture.Settle(g);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(local,1),"本地区禁止");Assert.IsTrue(TargetValidity.IsBarrierBlocking(far,1),"外地区不影响");
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);Assert.IsTrue(TargetValidity.IsBarrierBlocking(local,1),"到期恢复");
        }

        [Scenario("SCN-JZ073-AREA-ATTACHED-BARRIER")]
        public void TestJZ073_同地区双类别角色失去并禁止再获屏障()
        {
            var game = BtFixture.Game();
            string area = JzWmFixture.Area(game);
            game.AreaManager.AddPowerMark(area, 1, 3);
            var source = game.CardManager.CreateCardInstance(Load("JZ073"), 1);
            var dual = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 2);
            var ordinary = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ004"), 2);
            game.ZoneManager.AttachAndRegister(source, null, area);
            game.ZoneManager.AttachAndRegister(dual, null, area);
            game.ZoneManager.AttachAndRegister(ordinary, null, area);
            dual.SetGuard(true);
            ordinary.SetGuard(true);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, Effect(source, "JZ073_3_DenyBarrier"), null));
            JzWmFixture.Settle(game);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(dual, 1), "地区双类别角色也失去屏障");
            dual.Grant("Keyword", "屏障");
            Assert.IsFalse(dual.HasActiveKeyword("屏障"), "到期前的新授予也受压制");
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(ordinary, 1), "纯附属不受角色压制");
            game.EffectEngine.ExpireTurnEndEffects(game.EffectEngine.CurrentTurn);
            Assert.IsTrue(dual.HasActiveKeyword("屏障"));
        }

        [Scenario("SCN-JZ073-ACTIVATION-AREA-SNAPSHOT")]
        public void TestJZ073_来源离场仍禁止发动地区屏障()
        {
            var game = BtFixture.Game();
            string area = JzWmFixture.Area(game);
            game.AreaManager.AddPowerMark(area, 1, 3);
            var source = game.CardManager.CreateCardInstance(Load("JZ073"), 1);
            game.ZoneManager.AttachAndRegister(source, null, area);
            var local = JzWmFixture.Field(game, JzWmFixture.Probe("original-area"), 2);
            var far = JzWmFixture.Field(game, JzWmFixture.Probe("other-area"), 2, 1);
            local.SetGuard(true);
            far.SetGuard(true);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, Effect(source, "JZ073_3_DenyBarrier"), null));
            game.ZoneManager.MoveToHand(source, 1);
            JzWmFixture.Settle(game);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(local, 1), "来源离场后仍以发动地区结算");
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(far, 1));
        }
        [Scenario("SCN-WM038-BOUNDARY-FA24B6AF84")]
        public void TestWM038_真实进场标志放在宿主而非附属()
        {
            var g=JzWmFixture.Game();var host=JzWmFixture.Field(g,JzWmFixture.Probe("human","人类"));
            var source=g.CardManager.CreateCardInstance(Load("WM038"),1);g.ZoneManager.AttachAndRegister(source,host);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1,host.Counters.TryGetValue("时间标志",out int n)?n:0,"宿主收到标志");
            Assert.IsFalse(source.Counters.ContainsKey("时间标志"),"附属不误获");
        }
        [Scenario("SCN-WM073-WIRING-F65B4FDA26")]
        [Scenario("SCN-WM073-BOUNDARY-F65B4FDA26")]
        public void TestWM073_全场按每张实际眼图标数加一造成创伤()
        {
            var g=JzWmFixture.Game();var a=JzWmFixture.Field(g,JzWmFixture.Probe("runtime"));a.Grant("Attribute","调查",2);
            var t=JzWmFixture.Probe("white");t.FirstStrikeInvestigation=4;var b=JzWmFixture.Field(g,t,2,1);
            var none=JzWmFixture.Field(g,JzWmFixture.Probe("none"));
            var strippedData=JzWmFixture.Probe("stripped");strippedData.Investigation=2;
            var stripped=JzWmFixture.Field(g,strippedData);stripped.Grant("Attribute","调查",-2);
            Cast(g,Spell(g,"WM073"));Assert.AreEqual(3,a.Trauma,"运行期2加1");Assert.AreEqual(5,b.Trauma,"外地区4加1");
            Assert.AreEqual(0,none.Trauma,"无眼图标排除");Assert.AreEqual(0,stripped.Trauma,"印刷图标已移除则排除");
        }
        [Scenario("SCN-WM009-BOUNDARY-B21B864BD0")]
        public void TestWM009_真实事务消灭异区敌我附属而保留宿主()
        {
            var g = BtFixture.Game();
            var firstHost = JzWmFixture.Field(g, JzWmFixture.Probe("wm009_host_a", "人类"));
            var secondHost = JzWmFixture.Field(g, JzWmFixture.Probe("wm009_host_b", "人类"), 2, 1);
            var firstAttachment = BtFixture.Hand(g, "WM038_xintulaoyin");
            var secondAttachment = BtFixture.Hand(g, "WM038_xintulaoyin", 2);
            g.ZoneManager.AttachAndRegister(firstAttachment, firstHost);
            g.ZoneManager.AttachAndRegister(secondAttachment, secondHost);
            JzWmFixture.Settle(g);
            var sorcery = BtFixture.Hand(g, "WM009_chenguichen");
            BtFixture.Action(g);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, sorcery.UID));
            Assert.AreEqual(CardZone.AttachedZone, firstAttachment.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, secondAttachment.CurrentZone);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, firstAttachment.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, secondAttachment.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, firstHost.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, secondHost.CurrentZone);
        }

        [Scenario("SCN-WM001-BOUNDARY-2E6687AF8D")]
        public void TestWM001_只有本次展示且本方有黄才开预测一窗口()
        {
            var g = JzWmFixture.Game();
            var student = BtFixture.Hand(g, "WM001_cuxinxuesheng");
            var other = BtFixture.Hand(g, "WM005_jiangongshijie", 2);
            g.ZoneManager.MoveToDeckBottom(student, 1);
            g.ZoneManager.MoveToDeckBottom(other, 2);
            var both = new List<CardInstance> { student, other };
            g.TurnManager.EmitPoints.SecretDuelEnded(0, both);
            Assert.IsTrue(g.StackManager.IsEmpty, "没有黄色资产时即使展示也不能预测");
            JzWmFixture.Asset(g, 2, CardColor.Yellow);
            g.TurnManager.EmitPoints.SecretDuelEnded(2, both);
            Assert.IsTrue(g.StackManager.IsEmpty, "敌方黄色资产不能满足本方条件");
            JzWmFixture.Asset(g, 1, CardColor.Yellow);
            g.TurnManager.EmitPoints.SecretDuelEnded(2, new List<CardInstance> { other });
            Assert.IsTrue(g.StackManager.IsEmpty, "本卡没展示不能触发");

            var gateway = TestGateway.InstallAny(g, new PendingGateway());
            g.TurnManager.EmitPoints.SecretDuelEnded(0, both);
            BtFixture.AssertStacked(g, student);
            JzWmFixture.Settle(g);
            var request = gateway.PendingRequestAt(0);
            Assert.IsNotNull(request);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.Prediction, request.RequestKind);
            Assert.AreEqual(1, request.PlayerId);
            Assert.AreEqual(1, request.Amount);
            gateway.AnswerLast();
            JzWmFixture.Settle(g);
        }

        [Scenario("SCN-WM005-BOUNDARY-F059CE8CC2")]
        [Scenario("SCN-WM005-BOUNDARY-DF3C06D414")]
        public void TestWM005_展示后黄血抓一及场上本方赢才抓一()
        {
            var g = JzWmFixture.Game();
            var envoy = BtFixture.Hand(g, "WM005_jiangongshijie");
            g.ZoneManager.MoveToDeckBottom(envoy, 1);
            var participants = new List<CardInstance> { envoy };
            JzWmFixture.Asset(g, 1, CardColor.Yellow);
            g.TurnManager.EmitPoints.SecretDuelEnded(1, participants);
            Assert.IsTrue(g.StackManager.IsEmpty, "单有黄色资产不足");
            JzWmFixture.Asset(g, 2, CardColor.Brown, MagicDomain.Blood);
            g.TurnManager.EmitPoints.SecretDuelEnded(2, participants);
            Assert.IsTrue(g.StackManager.IsEmpty, "敌方血资产不能满足本方条件");
            JzWmFixture.Asset(g, 1, CardColor.Brown, MagicDomain.Blood);
            int before = g.CardManager.GetHandCardsByOwner(1).Count;
            g.TurnManager.EmitPoints.SecretDuelEnded(2, participants);
            BtFixture.AssertStacked(g, envoy);
            JzWmFixture.Settle(g);
            Assert.AreEqual(before + 1, g.CardManager.GetHandCardsByOwner(1).Count);

            g.TurnManager.EmitPoints.SecretDuelWon(1);
            Assert.IsTrue(g.StackManager.IsEmpty, "牌库中的场上胜出触发不生效");
            g.ZoneManager.MoveToArea(envoy, JzWmFixture.Area(g), 1);
            g.TurnManager.EmitPoints.SecretDuelWon(2);
            Assert.IsTrue(g.StackManager.IsEmpty, "敌方胜出不触发");
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            BtFixture.AssertStacked(g, envoy);
            JzWmFixture.Settle(g);
            Assert.AreEqual(before + 2, g.CardManager.GetHandCardsByOwner(1).Count);
        }

        [Scenario("SCN-WM010-BOUNDARY-8494F8AB23")]
        public void TestWM010_只在墓地且本方赢得对抗时选回手()
        {
            var g = BtFixture.Game();
            var plan = BtFixture.Hand(g, "WM010_jihuasaergongzhidi");
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            Assert.IsTrue(g.StackManager.IsEmpty, "手牌中的卡不能收墓地触发");
            g.ZoneManager.MoveToGraveyard(plan, 1);
            g.TurnManager.EmitPoints.SecretDuelWon(2);
            Assert.IsTrue(g.StackManager.IsEmpty, "敌方获胜不触发");
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            BtFixture.AssertStacked(g, plan);
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, plan.CurrentZone);
        }

        [Scenario("SCN-WM036-BOUNDARY-B21E8F97AB")]
        public void TestWM036_实际事务由两席按先手顺序选择并逐位牺牲()
        {
            var g = BtFixture.Game();
            var ally = JzWmFixture.Field(g, JzWmFixture.Probe("wm036_ally"));
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("wm036_enemy"), 2, 1);
            var covert = JzWmFixture.Field(g, JzWmFixture.Probe("wm036_covert"));
            covert.SetCovert(true);
            var gateway = TestGateway.InstallAny(g, new PendingGateway());
            var spell = BtFixture.Hand(g, "WM036_jinguijin");
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID));
            JzWmFixture.Settle(g);
            var first = gateway.PendingRequestAt(0);
            Assert.IsNotNull(first);
            Assert.AreEqual(1, first.PlayerId);
            Assert.IsTrue(first.OptionUids.SequenceEqual(new[] { ally.UID }));
            gateway.AnswerAt(0, ally.UID);
            var second = gateway.PendingRequestAt(0);
            Assert.IsNotNull(second);
            Assert.AreEqual(2, second.PlayerId);
            Assert.IsTrue(second.OptionUids.SequenceEqual(new[] { enemy.UID }));
            Assert.AreEqual(CardZone.Graveyard, ally.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone);
            gateway.AnswerAt(0, enemy.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, ally.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
        }

        [Scenario("SCN-WM045-BOUNDARY-6C082DB430")]
        public void TestWM045_真实推进三才牺牲并仅洗同区同方多个暗藏者()
        {
            var g = BtFixture.Game();
            var first = JzWmFixture.Field(g, JzWmFixture.Probe("wm045_first"));
            var second = JzWmFixture.Field(g, JzWmFixture.Probe("wm045_second"));
            var opponent = JzWmFixture.Field(g, JzWmFixture.Probe("wm045_opponent"), 2);
            var distant = JzWmFixture.Field(g, JzWmFixture.Probe("wm045_distant"), 1, 1);
            var plan = StartPlan(g, "WM045_jihuaxinzhixu");
            var random = new ReverseShuffleRandom();
            g.EffectEngine.CovertShuffleRng = random;
            AdvanceUntilTrigger(g, plan, 3);
            Assert.IsFalse(first.IsCovert || second.IsCovert || opponent.IsCovert || distant.IsCovert);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);
            Assert.IsTrue(first.IsCovert && second.IsCovert && opponent.IsCovert && distant.IsCovert);
            Assert.IsTrue(random.GroupSizes.SequenceEqual(new[] { 2 }), "异地区及敌方单卡不混入");
            var ordered = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1, first.ZoneDetailId);
            Assert.IsTrue(ordered.IndexOf(second) < ordered.IndexOf(first), "真实同地区列表采用洗混结果");
        }

        [Scenario("SCN-WM047-BOUNDARY-C87C42856F")]
        public void TestWM047_真实推进五才牺牲并消灭双方有领域的正面角色()
        {
            var g = BtFixture.Game();
            var domain = JzWmFixture.Probe("wm047_printed");
            domain.MagicDomains.Add(MagicDomain.Death);
            var ally = JzWmFixture.Field(g, domain);
            var foe = JzWmFixture.Field(g, JzWmFixture.Probe("wm047_granted"), 2, 1);
            foe.Grant("MagicDomain", "Death");
            Assert.IsTrue(foe.HasMagicDomain(MagicDomain.Death));
            var noDomain = JzWmFixture.Field(g, JzWmFixture.Probe("wm047_no_domain"));
            var covert = JzWmFixture.Field(g, domain, 2);
            covert.SetCovert(true);
            var plan = StartPlan(g, "WM047_jihuabeiaowufu");
            AdvanceUntilTrigger(g, plan, 5);
            Assert.AreEqual(CardZone.AreaZone, ally.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, foe.CurrentZone);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, ally.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, foe.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, noDomain.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone);
        }

        private static CardInstance StartPlan(GameInitializer g, string id)
        {
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            CouncilMarks.Add(council, g.CardManager, CouncilMarks.Secret);
            var plan = BtFixture.Hand(g, id);
            Assert.IsTrue(g.TurnManager.PlayCard(1, plan.UID, targetCardUid: council.UID, playFaceDown: true));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone);
            Assert.IsTrue(plan.IsPlanFaceDown);
            BtFixture.Action(g);
            return plan;
        }

        private static void AdvanceUntilTrigger(GameInitializer g, CardInstance plan, int required)
        {
            for (int i = 1; i <= required; i++)
            {
                Assert.IsTrue(g.TurnManager.AdvancePlan(1, plan.UID, out string error), error);
                Assert.AreEqual(i, plan.Counters["推进标志"]);
                Assert.AreEqual(i == required ? 1 : 0, g.StackManager.Entries.Count(e => e.SourceCardUid == plan.UID));
                Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone);
            }
        }

        private sealed class ReverseShuffleRandom : Script.Game.IRandomSource
        {
            public readonly List<int> GroupSizes = new();
            public int Next(int maxExclusive) => 0;
            public int Next(int minInclusive, int maxExclusive) => minInclusive;
            public void Shuffle<T>(IList<T> list)
            {
                GroupSizes.Add(list.Count);
                for (int i = 0; i < list.Count / 2; i++)
                {
                    int opposite = list.Count - i - 1;
                    (list[i], list[opposite]) = (list[opposite], list[i]);
                }
            }
        }

        [Scenario("SCN-WM082-WIRING-398FAAA50C")]
        [Scenario("SCN-WM082-BOUNDARY-398FAAA50C", "AREA_ARRIVAL_REVEAL")]
        public void TestWM082_入区抓牌覆盖打出现身和跨区且只命中指定地区()
        {
            foreach (var (route, category) in new[] { ("打出", "荒野"), ("付费现身", "山脉"),
                         ("效果现身", "毁灭"), ("跨区", "荒野"), ("跨区", "普通") })
            {
                var g = BtFixture.Game();
                string start = JzWmFixture.Area(g), destination = JzWmFixture.Area(g, 1);
                var district = g.AreaManager.GetAreaInstance(destination);
                district.ApplyTransform(new AreaCardData { UID = "wm082_district", CardName = "入区测试地区" });
                if (category == "毁灭") g.AreaManager.AddDestroyMark(destination);
                else if (category != "普通")
                    district.Grant("SubCategory", category);
                var card = BtFixture.Hand(g, "WM082_luodandemilu");
                if (route == "跨区")
                {
                    g.ZoneManager.MoveToArea(card, start, 1);
                    JzWmFixture.Settle(g);
                }
                if (route is "付费现身" or "效果现身")
                {
                    int cardsBeforeDeploy = g.CardManager.GetHandCardsByOwner(1).Count;
                    Assert.IsTrue(g.PlayerActionService.DeployCovert(1, card.UID, destination));
                    JzWmFixture.Settle(g);
                    Assert.IsTrue(card.IsCovert);
                    Assert.AreEqual(cardsBeforeDeploy - 1, g.CardManager.GetHandCardsByOwner(1).Count, "只派遣时不抓牌");
                    BtFixture.Action(g);
                }
                int before = g.CardManager.GetHandCardsByOwner(1).Count;
                if (route == "打出")
                    Assert.IsTrue(g.PlayerActionService.PlayCard(1, card.UID, targetUid: destination));
                else if (route == "付费现身") Assert.IsTrue(g.PlayerActionService.RevealCovert(1, card.UID));
                else if (route == "效果现身") g.CardManager.RevealCard(card);
                else Assert.IsTrue(g.CardManager.MoveCardToArea(card, destination));
                JzWmFixture.Settle(g);
                Assert.AreEqual(destination, card.ZoneDetailId, route);
                Assert.AreEqual(before - (route == "打出" ? 1 : 0) + (category == "普通" ? 0 : 1),
                    g.CardManager.GetHandCardsByOwner(1).Count, $"{route}／{category}");
                Assert.IsTrue(g.CardManager.MoveCardToArea(card, destination));
                Assert.IsTrue(g.StackManager.IsEmpty, "同区不构成再次入区");
            }
        }

        [Scenario("SCN-WM092-WIRING-EEF5B4680D")]
        [Scenario("SCN-WM092-BOUNDARY-EEF5B4680D")]
        [Scenario("SCN-WM092-WIRING-48410A0355")]
        [Scenario("SCN-WM092-BOUNDARY-48410A0355")]
        public void TestWM092_真实计划仅秘密状态遭敌方检视或消灭才抓二()
        {
            foreach (bool destroy in new[] { false, true })
            foreach (var (secret, seat) in new[] { (true, 2), (true, 1), (false, 2) })
            {
                var g = BtFixture.Game();
                if (!destroy)
                {
                    var spy = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM076_wodi"), 2);
                    JzWmFixture.Settle(g);
                    Assert.AreEqual(1, spy.ControllerId, "实际卧底授权敌方检视我方秘密计划");
                }
                var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                if (secret) CouncilMarks.Add(council, g.CardManager, CouncilMarks.Secret);
                var plan = BtFixture.Hand(g, "WM092_jihuashenmixueyanjiu");
                BtFixture.Action(g);
                Assert.IsTrue(g.TurnManager.PlayCard(1, plan.UID, targetCardUid: council.UID, playFaceDown: secret));
                JzWmFixture.Settle(g);
                Assert.AreEqual(secret, plan.IsPlanFaceDown);
                int hand = g.CardManager.GetHandCardsByOwner(1).Count;
                bool expected = secret && seat == 2;
                if (destroy) g.CardManager.DestroyInstance(plan, seat);
                else Assert.AreEqual(expected, g.PlayerActionService.InspectByHover(seat, plan.UID));
                Assert.AreEqual(expected ? 1 : 0, g.StackManager.Entries.Count(e => e.SourceCardUid == plan.UID
                    && e.EffectDataEffect?.EffectId == (destroy ? "WM092_5_Destroy" : "WM092_5_Inspect")));
                Assert.AreEqual(hand, g.CardManager.GetHandCardsByOwner(1).Count, "响应期间还没抓牌");
                JzWmFixture.Settle(g);
                Assert.AreEqual(hand + (expected ? 2 : 0), g.CardManager.GetHandCardsByOwner(1).Count);
            }
        }

        [Scenario("SCN-WM085-BOUNDARY-490B021703")]
        public void TestWM085_额外费用回包拒绝同UID换版及重复不足并保留成功路径()
        {
            foreach (string branch in new[] { "换版", "重复", "不足", "成功" })
            {
                var g = BtFixture.Game();
                var fodder = Enumerable.Range(0, 4)
                    .Select(i => JzWmFixture.Field(g, JzWmFixture.Probe($"wm085_fodder_{i}"))).ToArray();
                var ids = fodder.Select(c => c.UID).ToArray();
                var spell = BtFixture.Hand(g, "WM085_maoshidezhaohuan");
                var gateway = TestGateway.InstallAny(g, new PendingGateway());
                int mana = g.PlayerManager.GetAvailableMana(1);
                var play = g.TurnManager.PlayWithExtraCostAsync(1, spell.UID, JzWmFixture.Area(g), null);
                Assert.IsFalse(play.IsCompleted, branch);
                Assert.IsTrue(g.TurnManager.IsAtomicLocked);
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(4, request.NumberMin);
                Assert.AreEqual(4, request.NumberMax);
                Assert.IsTrue(ids.All(request.OptionUids.Contains));
                Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
                if (branch == "换版")
                {
                    var changed = fodder[0];
                    int version = changed.VersionId;
                    g.ZoneManager.MoveToHand(changed, 1);
                    g.ZoneManager.MoveToArea(changed, JzWmFixture.Area(g), 1);
                    Assert.AreNotEqual(version, changed.VersionId);
                }
                if (branch == "重复") ids[3] = ids[0];
                if (branch == "不足") ids = ids.Take(3).ToArray();
                gateway.AnswerManyAt(0, ids);
                Assert.IsTrue(play.IsCompleted, branch);
                bool succeeded = branch == "成功";
                Assert.AreEqual(succeeded, play.GetAwaiter().GetResult(), branch);
                Assert.AreEqual(succeeded ? CardZone.Stack : CardZone.Hand, spell.CurrentZone, branch);
                Assert.IsTrue(fodder.All(c => c.CurrentZone == (succeeded ? CardZone.Graveyard : CardZone.AreaZone)), branch);
                Assert.AreEqual(succeeded ? mana - spell.PlayerTemplate.Cost : mana, g.PlayerManager.GetAvailableMana(1));
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM085-WIRING-490B021703")]
        [Scenario("SCN-WM085-WIRING-A6CB776C9C")]
        [Scenario("SCN-WM085-BOUNDARY-A6CB776C9C")]
        public void TestWM085_真实额外费用不允许漏选且四张先牺牲再检索()
        {
            // 【WP04·2026-12-02】「隐秘：+3」是**卡数据**（`SecretValue`）而不是效果节点，
            // 之前台账这一行没有任何断言 ⇒ 谁把 3 改成 2 都不会红。这里补上唯一该有的那一句。
            Assert.AreEqual(3, Load("WM085").SecretValue, "「隐秘：+3」应落在卡数据 SecretValue 上");
            var g=JzWmFixture.Game();var fodder=new List<CardInstance>();for(int i=0;i<4;i++)fodder.Add(JzWmFixture.Field(g,JzWmFixture.Probe("fodder"+i)));
            var t=JzWmFixture.Probe("outsider","异界");var found=g.CardManager.CreateCardInstance(t,1);g.ZoneManager.MoveToDeckTop(found,1,true);
            var spell=Spell(g,"WM085");string area=JzWmFixture.Area(g,1);
            Assert.IsFalse(g.TurnManager.PlayCard(1,spell.UID,area,null,null,-1,null,fodder.Take(3).Select(c=>c.UID).ToList()),"少选四张费用不能打出");
            Assert.IsTrue(fodder.All(c=>c.CurrentZone==CardZone.AreaZone),"失败不误付代价");
            Assert.IsTrue(g.TurnManager.PlayCard(1,spell.UID,area,null,null,-1,null,fodder.Select(c=>c.UID).ToList()),"四张费用通过");
            Assert.IsTrue(fodder.All(c=>c.CurrentZone==CardZone.Graveyard),"入栈前已付费用");
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone);
            Assert.AreEqual(CardZone.Deck, found.CurrentZone, "响应前尚未检索和移动");
            JzWmFixture.Settle(g);
            Assert.AreEqual(area,found.ZoneDetailId,"异界角色置于所选地区");Assert.IsFalse(found.IsCovert,"正面进场");
        }
        [Scenario("SCN-WM087-WIRING-B229870285")]
        public void TestWM087_快速打出只回收目标地区登记后的合格死亡()
        {
            var g=JzWmFixture.Game();var spell=Spell(g,"WM087");string area=JzWmFixture.Area(g);
            Assert.AreEqual(PlayTiming.Response,Effect(spell,"WM087_2_WatchDeaths").PlayTiming,"快速行动不是普通行动");
            Cast(g,spell,area);var dead=JzWmFixture.Field(g,JzWmFixture.Probe("dead"));
            g.CardManager.DestroyInstance(dead,2);g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(area,dead.ZoneDetailId,"敌方消灭的角色回目标地区");
        }
        [Scenario("SCN-WM087-BOUNDARY-B229870285")]
        public void TestWM087_真实打出后离墓回墓只跳过变版角色()
        {
            var g = JzWmFixture.Game();
            var spell = Spell(g, "WM087");
            string area = JzWmFixture.Area(g);
            Cast(g, spell, area);
            var changed = JzWmFixture.Field(g, JzWmFixture.Probe("TS_wm087_changed"));
            var kept = JzWmFixture.Field(g, JzWmFixture.Probe("TS_wm087_kept"));
            g.CardManager.DestroyInstance(changed, 2);
            g.CardManager.DestroyInstance(kept, 2);
            int locked = changed.VersionId;
            g.ZoneManager.MoveToHand(changed, 1);
            g.ZoneManager.MoveToGraveyard(changed, 1);
            Assert.AreNotEqual(locked, changed.VersionId, "同 UID 回到同一墓地，版本仍不同");
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(CardZone.Graveyard, changed.CurrentZone, "不回收变版角色");
            Assert.AreEqual(CardZone.AreaZone, kept.CurrentZone, "未变版死亡角色仍独立回场");
            Assert.AreEqual(area, kept.ZoneDetailId, "返回登记地区");
        }

        [Scenario("SCN-WM097-BOUNDARY-D40C9650EC")]
        public void TestWM097_只有本方隐秘才能发动且只移动时间标志()
        {
            foreach (bool attachmentHost in new[] { false, true })
            {
                var g = BtFixture.Game();
                var source = BtFixture.Hand(g, "WM097_shuaibianjishiqi");
                var own = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                var enemy = CouncilMarks.GetCouncil(g.ZoneManager, 2);
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, source.UID, targetCardUid: own.UID));
                JzWmFixture.Settle(g);
                CardInstance target = JzWmFixture.Field(g, JzWmFixture.Probe("wm097_recipient"));
                if (attachmentHost)
                {
                    var recipient = BtFixture.Hand(g, "WM097_shuaibianjishiqi");
                    g.ZoneManager.AttachAndRegister(recipient, own);
                    target = recipient;
                }
                g.CardManager.AddCounter(source, "时间标志", 3);
                g.CardManager.AddCounter(source, "锁定标志", 1);
                g.CardManager.AddCounter(target, "时间标志", 1);
                CouncilMarks.Add(enemy, g.CardManager, CouncilMarks.Secret);
                var effect = Effect(source, "WM097_2_MoveAllTimeMarkersToTarget");
                BtFixture.Action(g);
                Assert.IsFalse(g.PlayerActionService.ActivateAbility(source, effect, target), "只有敌方有隐秘时，发动必须失败");
                Assert.IsFalse(source.IsTapped, "拒绝时不支付横置");
                Assert.IsTrue(g.StackManager.IsEmpty);
                CouncilMarks.Add(own, g.CardManager, CouncilMarks.Secret);
                Assert.IsTrue(g.PlayerActionService.ActivateAbility(source, effect, target));
                Assert.IsTrue(source.IsTapped, "成功时先横置");
                Assert.AreEqual(1, target.Counters["时间标志"], "响应前不搬标志");
                g.CardManager.RemoveCounter(own, CouncilMarks.Secret);
                JzWmFixture.Settle(g);
                Assert.AreEqual(4, target.Counters["时间标志"], "合法发动后无需再次满足发动前提");
                Assert.IsFalse(source.Counters.ContainsKey("时间标志"));
                Assert.AreEqual(1, source.Counters["锁定标志"]);
                Assert.IsFalse(target.Counters.ContainsKey("锁定标志"));
            }
        }

        [Scenario("SCN-WM091-WIRING-F7FE4C9F6F")]
        public void TestWM091_真实死亡触发收标志后牺牲转移不得重复搬运()
        {
            var g=JzWmFixture.Game();var vase=g.CardManager.CreateCardInstance(Load("WM091"),1);
            g.ZoneManager.AttachAndRegister(vase,g.ZoneManager.GetZoneCards(CardZone.CouncilZone,1)[0]);
            var dead=JzWmFixture.Field(g,JzWmFixture.Probe("dead"));g.CardManager.AddCounter(dead,"时间标志",3);
            g.CardManager.DestroyInstance(dead,2);JzWmFixture.Settle(g);Assert.AreEqual(3,vase.Counters["时间标志"],"真实死亡触发搬入");
            var target=JzWmFixture.Field(g,JzWmFixture.Probe("target"));g.TurnManager.CurrentPhase=TurnManager.TurnPhase.ActionFirst;g.TurnManager.PriorityPlayerId=1;
            var ability=Effect(vase,"WM091_3_SacrificeTransfer");Assert.IsTrue(g.PlayerActionService.ActivateAbility(vase,ability,target),"真实发动先牺牲");
            Assert.AreEqual(CardZone.Graveyard,vase.CurrentZone,"费用已付");JzWmFixture.Settle(g);
            Assert.AreEqual(3,target.Counters.TryGetValue("时间标志",out int n)?n:0,"死亡快照转入目标");
            g.EffectEngine.ResolveEffect(ability,vase,target);Assert.AreEqual(3,target.Counters["时间标志"],"快照不得重复白送");
        }
        public void TestWM091_只收本方正面角色而不收暗藏者和敌方()
        {
            var g=JzWmFixture.Game();var vase=g.CardManager.CreateCardInstance(Load("WM091"),1);
            g.ZoneManager.AttachAndRegister(vase,g.ZoneManager.GetZoneCards(CardZone.CouncilZone,1)[0]);
            var covert=JzWmFixture.Field(g,JzWmFixture.Probe("covert"));covert.SetCovert(true);
            var enemy=JzWmFixture.Field(g,JzWmFixture.Probe("enemy"),2);
            g.CardManager.AddCounter(covert,"时间标志",2);g.CardManager.AddCounter(enemy,"时间标志",3);
            g.CardManager.DestroyInstance(covert,2);g.CardManager.DestroyInstance(enemy,1);JzWmFixture.Settle(g);
            Assert.IsFalse(vase.Counters.ContainsKey("时间标志"),"角色不包含暗藏者；本方不包含敌方");
        }
    }
}
