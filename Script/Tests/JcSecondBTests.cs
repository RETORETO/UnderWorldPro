using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public class JcSecondBTests : TestRunner
    {
        private const string Ward = "JC121_kongmingyushou";
        private const string Hermit = "MSJC015_yinshi";

        private static CardInstance Council(GameInitializer g, string id)
        {
            var template = Godot.ResourceLoader.Load<CouncilCardData>($"res://Cards/Data/CouncilCards/JC/{id}.tres");
            var council = g.CardManager.CreateCardInstance(template, 1);
            g.ZoneManager.MoveToCouncil(council, 1);
            return council;
        }

        private static EffectData Option(CardInstance council, int index)
            => council.CouncilTemplate.ActivationOptions[index].EffectDataList[0];

        private static CardInstance Attach(GameInitializer g, string id, CardInstance host)
        {
            var card = BtFixture.Hand(g, id, host.ControllerId);
            g.ZoneManager.AttachAndRegister(card, host);
            Assert.AreEqual(host, card.AttachedTo);
            return card;
        }

        private static void Protect(GameInitializer g, CardInstance host)
        {
            var tattoo = Attach(g, "BH014_budongmingwangwenshen", host);
            var payment = JzWmFixture.Field(g, JzWmFixture.Probe("jc-protect-cost", "猎手"));
            BtFixture.Action(g);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(tattoo,
                BtFixture.Effect(tattoo, "BH014_3_FriendlyDestructionProtectionSnapshot"), null, -1, payment.UID));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, payment.CurrentZone);
            Assert.IsTrue(g.EffectEngine.HasDestructionProtection(host));
            BtFixture.Action(g);
        }

        [Scenario("SCN-JC-DEC12-D03")]
        public void TestMSJC013_只为直接消灭成功的牌抓牌()
        {
            foreach (bool mixed in new[] { false, true })
            {
                var g = BtFixture.Game();
                var council = Council(g, "MSJC013_jishizhe");
                var protectedCard = JzWmFixture.Field(g, JzWmFixture.Probe("timer-protected"));
                protectedCard.AddCounter("时间标志", 3);
                Protect(g, protectedCard);
                var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("timer-enemy"), 2);
                var equipment = Attach(g, "JC093_yuanlingzhouren", enemy);
                enemy.AddCounter("时间标志", mixed ? 3 : 2);
                equipment.AddCounter("时间标志", mixed ? 3 : 2);
                var before = g.TurnManager.GetHandOf(1).Count;
                Assert.IsTrue(g.EffectEngine.ActivateAbility(council, Option(council, 1), null));
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AreaZone, protectedCard.CurrentZone);
                Assert.AreEqual(mixed ? CardZone.Graveyard : CardZone.AreaZone, enemy.CurrentZone);
                Assert.AreEqual(mixed ? CardZone.Graveyard : CardZone.AttachedZone, equipment.CurrentZone);
                Assert.AreEqual(before + (mixed ? 1 : 0), g.TurnManager.GetHandOf(1).Count,
                    "消灭被阻止及宿主连带送墓均不计入");
            }
        }

        [Scenario("SCN-JC-DEC12-D04")]
        public void TestMSJC014_仅第一项指定敌方暗藏者()
        {
            var g = BtFixture.Game();
            var council = Council(g, "MSJC014_shaobing");
            Assert.IsTrue(council.CouncilTemplate.CardText.Contains("第一项行动只能指定敌方暗藏者"));
            var first = Option(council, 0).Target;
            Assert.AreEqual(TargetKind.Covert, first.Kind);
            Assert.IsTrue(first.Restrictions.Contains(TargetRestriction.Enemy));
            var reference = Option(council, 1).TargetSlots[1].Spec;
            Assert.AreEqual(TargetKind.Character, reference.Kind);
            Assert.IsTrue(reference.IncludeCovert && reference.Restrictions.Contains(TargetRestriction.HasCounter));
        }

        [Scenario("SCN-JC-DEC12-D05")]
        public void TestMSJC015_开局触发仅入栈一次结算才放标志()
        {
            var g = new GameInitializer { DebugSeed = 20261212 };
            g.InitializeAll();
            g.DealOpeningHands();
            g.PlayerActionService.SetupInitialAreas(2);
            var council = Council(g, Hermit);
            Assert.IsTrue(council.CouncilTemplate.CardText.Contains("触发：在每局游戏开始时"));
            g.ApplyCouncilOpeningEffectsOnce();
            g.ApplyCouncilOpeningEffectsOnce();
            Assert.AreEqual(1, g.StackManager.Entries.Count(e => e.SourceCardUid == council.UID));
            Assert.IsFalse(council.Counters.ContainsKey("隐秘"));
            g.TurnManager.StartGame();
            BtFixture.Action(g);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, council.Counters["隐秘"]);
        }

        [Scenario("SCN-JC-DEC12-D06")]
        public void TestMSJC015_结算可取消不退代价仅选牌后向对方展示()
        {
            foreach (bool show in new[] { false, true })
            {
                var g = BtFixture.Game();
                var council = Council(g, Hermit);
                var candidate = BtFixture.Hand(g, "JC056_diqujingyuan");
                for (int i = 0; i < 3; i++) BtFixture.Hand(g, "JC049_shenyuanxiyu");
                string area = JzWmFixture.Area(g, 1);
                var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendInspect = true });
                int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.EffectEngine.ActivateAbility(council, Option(council, 0), null, -1, null, area));
                Assert.AreEqual(0, gateway.PendingCount);
                BtFixture.AssertStacked(g, council);
                JzWmFixture.Invoke(g, "ResolveStackTop");
                var req = gateway.PendingRequestAt(0);
                Assert.IsNotNull(req);
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req.RequestKind);
                Assert.IsTrue(!req.ForceChoice && req.OptionUids.Contains(candidate.UID));
                Assert.IsTrue(ChoiceFallback.Build(req).Cancelled, "无决策回包不得默认展示首张");
                if (show)
                {
                    gateway.AnswerAt(0, candidate.UID);
                    var inspect = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.InspectCards, inspect.RequestKind);
                    Assert.AreEqual(2, inspect.PlayerId);
                    Assert.IsTrue(inspect.OptionUids.SequenceEqual(new[] { candidate.UID }));
                    Assert.AreEqual(CardZone.Hand, candidate.CurrentZone);
                    gateway.AnswerAt(0, candidate.UID);
                    Assert.AreEqual(CardZone.AreaZone, candidate.CurrentZone);
                    Assert.IsTrue(candidate.IsCovert && candidate.ZoneDetailId == area);
                }
                else
                {
                    gateway.CancelAt(0);
                    Assert.IsFalse(gateway.Requests.Any(r => r.RequestKind == ChoiceRequest.Kind.InspectCards));
                    Assert.AreEqual(CardZone.Hand, candidate.CurrentZone);
                }
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.AreEqual(mana - 3, g.PlayerManager.GetAvailableMana(1));
                Assert.IsTrue(council.IsTapped);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-JC-DEC12-C11")]
        public void TestJC121_独立御守兼具附属和角色资格没有虚构宿主()
        {
            foreach (var id in new[] { "JC107_bengtadeshikong", "JC135_yuzhen", "JC113_wuxingdaodanjing" })
            {
                var g = BtFixture.Game();
                var ward = JzWmFixture.Field(g, JzWmFixture.Load("JC", Ward));
                JzWmFixture.Settle(g);
                var ordinary = JzWmFixture.Field(g, JzWmFixture.Probe("ward-ordinary"));
                Assert.IsTrue(CardManager.AcceptsTargetKind(ward, TargetKind.Character));
                Assert.IsTrue(CardManager.AcceptsTargetKind(ward, TargetKind.Attachment));
                var projected = ZoneManager.ProjectCard(ward, CardZone.AreaZone, 2);
                Assert.IsTrue(Script.Net.Godot.BotTactics.MatchesStackAttachment(projected));
                projected.IsCovert = true;
                Assert.IsFalse(Script.Net.Godot.BotTactics.MatchesStackAttachment(projected));
                projected.IsCovert = false;
                projected.IsHidden = true;
                Assert.IsFalse(Script.Net.Godot.BotTactics.MatchesStackAttachment(projected));
                Assert.IsFalse(ward.IsAttached);
                Assert.IsNull(ward.AttachedTo);
                var spec = new TargetSpec { Kind = TargetKind.Attachment };
                Assert.IsTrue(TargetZonePool.Collect(spec, 1, g.ZoneManager).SequenceEqual(new[] { ward }));
                ward.SetCovert(true);
                Assert.IsFalse(CardManager.AcceptsTargetKind(ward, TargetKind.Attachment));
                Assert.IsFalse(TargetZonePool.Collect(spec, 1, g.ZoneManager).Contains(ward));
                ward.SetCovert(false);
                var source = BtFixture.Hand(g, id);
                BtFixture.Action(g);
                if (id.StartsWith("JC113"))
                {
                    g.EffectEngine.ResolveEffect(BtFixture.Effect(source,
                        "JC113_A_EnterEachPlayerSacrificesAttachment"), source, null);
                }
                else
                {
                    Assert.IsTrue(g.CardManager.IsLegalPlayTarget(source, ward));
                    int before = g.PlayerManager.GetAvailableMana(1);
                    Assert.IsTrue(g.TurnManager.PlayCard(1, source.UID, targetCardUid: ward.UID), g.TurnManager.LastPlayDenyReason);
                    if (id.StartsWith("JC135"))
                        Assert.AreEqual(before - source.PlayerTemplate.Cost - ward.PlayerTemplate.Cost,
                            g.PlayerManager.GetAvailableMana(1));
                    JzWmFixture.Settle(g);
                }
                Assert.AreEqual(CardZone.Graveyard, ward.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, ordinary.CurrentZone);
            }
        }

        [Scenario("SCN-JC-DEC12-C12")]
        public void TestJC121_宿主离场消灭御守独立死亡与保护归库边界()
        {
            foreach (var mode in new[] { "消灭", "回手", "翻面", "赢取", "保护" })
            {
                var g = BtFixture.Game();
                var host = JzWmFixture.Field(g, JzWmFixture.Probe("ward-host"), 1, 1);
                var ward = Attach(g, Ward, host);
                JzWmFixture.Settle(g);
                var stone = g.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC124_nigulasileimei"), 1);
                DeckLevelTriggerRule.RegisterFromDeck(1, new List<CardInstance> { stone });
                ward.AddCounter("哲人石标志", 1);
                var version = ward.VersionId;
                switch (mode)
                {
                    case "保护":
                        Protect(g, host);
                        Assert.IsTrue(g.EffectEngine.HasDestructionProtection(ward));
                        g.ZoneManager.MoveToHand(host, 1);
                        Assert.AreEqual(CardZone.AreaZone, ward.CurrentZone);
                        Assert.AreEqual(JzWmFixture.Area(g, 1), ward.ZoneDetailId);
                        Assert.AreEqual(version, ward.VersionId);
                        Assert.IsFalse(ward.IsAttached || ward.AttachedTo != null || host.AttachedCards.Contains(ward));
                        Assert.IsTrue(g.EffectEngine.HasDestructionProtection(ward));
                        break;
                    case "赢取":
                        g.ZoneManager.EnterAreaWonMode(() => g.ZoneManager.MoveToDeckBottom(host, 1));
                        Assert.AreEqual(CardZone.Deck, ward.CurrentZone);
                        break;
                    case "翻面": host.SetCovert(true); break;
                    case "回手": g.ZoneManager.MoveToHand(host, 1); break;
                    default: g.CardManager.DestroyInstance(host); break;
                }
                bool death = mode is not ("保护" or "赢取");
                Assert.AreEqual(death ? 1 : 0, g.StackManager.Entries.Count(entry => entry.SourceCardUid == stone.UID), mode);
                if (!death) continue;
                Assert.AreEqual(CardZone.Graveyard, ward.CurrentZone, mode);
                Assert.AreEqual(JzWmFixture.Area(g, 1), ward.LastDeathAreaUid);
                Assert.IsTrue(ward.HadCounterAtDeath("哲人石标志"));
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AreaZone, ward.CurrentZone);
                Assert.AreEqual(JzWmFixture.Area(g, 1), ward.ZoneDetailId);
            }
        }

        [Scenario("SCN-JC-DEC12-C13")]
        public void TestJC121_嵌套附属跟随统计去重防环()
        {
            var g = BtFixture.Game();
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("ward-host"));
            var ward = Attach(g, Ward, host);
            JzWmFixture.Settle(g);
            var blade = Attach(g, "JC093_yuanlingzhouren", ward);
            var independent = BtFixture.Hand(g, "XG028_weijinpinlinshishourongsuo");
            g.ZoneManager.AttachAndRegister(independent, null, JzWmFixture.Area(g));
            string initial = JzWmFixture.Area(g), destination = JzWmFixture.Area(g, 1);
            Assert.IsTrue(EffectEngine.IsAttachmentBlocked(ward, blade), "不可结附到自己的下层附属");
            var enemy = JzWmFixture.Probe("ward-spirit-check");
            enemy.MagicDomains.Add(MagicDomain.Mind);
            JzWmFixture.Field(g, enemy, 2, 1);
            int version = blade.VersionId;
            g.ZoneManager.MoveToArea(host, destination, 1);
            Assert.AreEqual(destination, ward.ZoneDetailId);
            Assert.AreEqual(destination, blade.ZoneDetailId);
            Assert.AreEqual(initial, independent.ZoneDetailId);
            Assert.AreEqual(version, blade.VersionId);
            var cards = g.ZoneManager.GetAllCardsInAreaIncludingAttached(destination);
            Assert.AreEqual(1, cards.Count(c => c.UID == blade.UID));
            Assert.IsFalse(g.ZoneManager.GetAllCardsInAreaIncludingAttached(initial).Contains(blade));
            Assert.IsTrue(DamageRules.IsSpiritPrevention(ward, g.ZoneManager), "御守与咒刃合计两个领域，多于敌方一个");
            g.ZoneManager.MoveToGraveyard(blade, 1);
            Assert.IsFalse(DamageRules.IsSpiritPrevention(ward, g.ZoneManager));
        }

        [Scenario("SCN-JC-DEC12-C16")]
        public void TestJC099_持续句自指与资源名一致()
        {
            var ghost = JzWmFixture.Load("JC", "JC099_paihuaideguihun");
            Assert.IsTrue(ghost.Effects.Any(line => line.Contains("只要" + ghost.CardName + "在场且未横置")));
        }
    }
}
