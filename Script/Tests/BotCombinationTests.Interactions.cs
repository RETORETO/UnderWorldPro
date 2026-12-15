using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    public sealed partial class BotCombinationTests
    {
        [Scenario("SCN-BOT-PAIR-JC047-JZ041")]
        public void TestPair_JC047_JZ041()
        {
            foreach (string variant in new[] { "absent", "attached", "death", "blink", "detached" })
            {
                var g = BtFixture.Game();
                var host = Unit(g, variant == "death" ? "JC125" : "BQ035");
                var neighbor = Unit(g, "JC080", 2);
                var outside = Unit(g, "BH039", 2, 1);
                var ring = variant == "absent" ? null : Cast(g, "JZ041", null, host);
                BtFixture.Action(g);
                var fire = BtFixture.Hand(g, "JC047_liehuozhongwei");
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, fire.UID, Area(g)), variant);
                if (variant == "detached") g.ZoneManager.MoveToHand(ring, 1);
                if (variant == "blink")
                {
                    int version = host.VersionId;
                    g.ZoneManager.MoveToHand(host, 1);
                    g.ZoneManager.MoveToArea(host, Area(g), 1);
                    Assert.IsTrue(host.VersionId != version);
                    Assert.AreEqual(CardZone.Graveyard, ring.CurrentZone);
                }
                Settle(g);
                Assert.AreEqual(1, neighbor.Damage, variant);
                Assert.AreEqual(0, neighbor.Trauma);
                Assert.AreEqual(0, outside.Damage);
                Assert.AreEqual(variant == "death" ? CardZone.Graveyard : CardZone.AreaZone, host.CurrentZone, variant);
                if (variant != "death") Assert.AreEqual(1, host.Damage, variant);
                Assert.AreEqual(variant == "attached" ? 1 : 0, host.Trauma, variant);
            }
        }

        [Scenario("SCN-BOT-PAIR-WM008-XQ033")]
        public void TestPair_WM008_XQ033()
        {
            foreach (bool counter in new[] { false, true })
            {
                var g = BtFixture.Game();
                var local = Unit(g, "JC084");
                var both = Unit(g, "BH017", 2);
                var none = Unit(g, "JC125");
                var remote = Unit(g, "JC084", 2, 1);
                Settle(g);
                BtFixture.Action(g);
                var spell = BtFixture.Hand(g, "XQ033_cibei");
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID, Area(g)));
                BtFixture.AssertStacked(g, spell);
                if (counter) BtFixture.Response(g, "WM008_niuqumingyun", spell);
                Settle(g);
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                foreach (var target in new[] { local, both })
                {
                    Assert.AreEqual(counter ? CardZone.AreaZone : CardZone.Deck, target.CurrentZone);
                    Assert.AreEqual(!counter, g.TurnManager.GetDeckOf(target.OwnerId).Contains(target));
                    Assert.IsFalse(g.TurnManager.GetDeckOf(3 - target.OwnerId).Contains(target));
                }
                Assert.AreEqual(CardZone.AreaZone, none.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, remote.CurrentZone);
                // 终止的栈项不得压制下一次合法洗回。
                if (counter)
                {
                    Cast(g, "XQ033", Area(g));
                    Assert.AreEqual(CardZone.Deck, both.CurrentZone);
                }
            }
        }

        [Scenario("SCN-BOT-PAIR-WM066-XQ045")]
        public void TestPair_WM066_XQ045()
        {
            foreach (string change in new[] { "no-seal", "sealed", "removed", "blink", "no-purple" })
            {
                var g = BtFixture.Game();
                if (change == "no-purple")
                    foreach (var asset in g.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).ToList())
                        g.ZoneManager.MoveToGraveyard(asset, 1);
                var host = Unit(g, "JC125");
                var seal = BtFixture.Hand(g, "WM066_yuanchumuzhebeilasikesi");
                var gateway = TestGateway.InstallAny(g, new PendingGateway());
                if (change != "no-seal")
                {
                    Assert.IsTrue(g.TurnManager.SealCard(seal, host));
                    Assert.AreEqual(host, seal.SealedBy);
                    if (gateway.PendingCount > 0) gateway.AnswerAt(0, Area(g, 1));
                    Settle(g);
                }
                int CountTokens() => g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Count(c =>
                    c.PlayerTemplate?.UID == "TK005_mengyan" && c.ZoneDetailId == Area(g, 1));
                int expected = change is "no-seal" or "no-purple" ? 0 : 1;
                Assert.AreEqual(expected, CountTokens(), change);
                g.TurnManager.PriorityPlayerId = 2;
                var spell = BtFixture.Hand(g, "XQ045_poluerchu", 2);
                Assert.IsTrue(g.PlayerActionService.PlayCard(2, spell.UID, null, host.UID), change);
                if (change == "removed") g.ZoneManager.MoveToHand(seal, 1);
                if (change == "blink")
                {
                    g.ZoneManager.MoveToHand(host, 1);
                    g.ZoneManager.MoveToArea(host, Area(g), 1);
                }
                Settle(g);
                Assert.AreEqual(change is "sealed" or "no-purple" ? CardZone.Graveyard : CardZone.AreaZone,
                    host.CurrentZone, change);
                Assert.AreEqual(expected, CountTokens(), "封印或宿主离场不能追溯撤销已生成的梦魇");
            }
        }

        [Scenario("SCN-BOT-PAIR-BQ048-BQ043")]
        public void TestPair_BQ048_BQ043() => BqCoreAreaTests.CheckCommandSwap();

        [Scenario("SCN-BOT-PAIR-LC010-LC005")]
        public void TestPair_LC010_LC005() => AreaAura("LC010", "LC005");
        [Scenario("SCN-BOT-PAIR-LC010-JC076")]
        public void TestPair_LC010_JC076() => AreaAura("LC010", "JC076");
        [Scenario("SCN-BOT-PAIR-WM074-JC076")]
        public void TestPair_WM074_JC076() => AreaAura("WM074", "JC076");
        [Scenario("SCN-BOT-PAIR-WM074-LC005")]
        public void TestPair_WM074_LC005() => AreaAura("WM074", "LC005");

        private static void AreaAura(string code, string partner)
        {
            foreach (bool reverse in new[] { true, false })
            {
                var g = BtFixture.Game();
                var monk = Unit(g, partner);
                var ordinary = Unit(g, "JC125");
                Settle(g);
                int basis = monk.CurrentDefense;
                bool slow = code == "WM074";
                void Check(int sources, bool local = true, bool friendly = true)
                {
                    Assert.AreEqual(basis + (!slow && local && friendly ? sources : 0), monk.CurrentDefense);
                    Assert.AreEqual(1, ordinary.CurrentDefense);
                    Assert.AreEqual(slow && local && sources > 0, monk.HasActiveKeyword("迟缓"));
                    Assert.AreEqual(slow && sources > 0, ordinary.HasActiveKeyword("迟缓"));
                }
                Check(0);
                var a = Cast(g, code, Area(g));
                Check(1);
                var b = Cast(g, code, Area(g));
                Check(2);
                g.ZoneManager.MoveToArea(monk, Area(g, 1), 1);
                Check(2, false);
                g.ZoneManager.MoveToArea(monk, Area(g), 1);
                Check(2);
                g.ZoneManager.ChangeController(monk, 2);
                Check(2, true, false);
                g.ZoneManager.ChangeController(monk, 1);
                Check(2);
                g.ZoneManager.MoveToHand(reverse ? b : a, 1);
                Check(1);
                g.ZoneManager.MoveToHand(reverse ? a : b, 1);
                Check(0);
                g.ZoneManager.AttachAndRegister(a, null, Area(g));
                Check(1);
            }
        }

        [Scenario("SCN-BOT-PAIR-CQ028-XQ046")]
        public void TestPair_CQ028_XQ046()
        {
            foreach (bool changed in new[] { false, true })
            {
                var g = BtFixture.Game();
                var corpse = BtFixture.Grave(g, ChoiceSpecTextSource.LoadByCardId("XQ046"));
                var spell = BtFixture.Hand(g, "CQ028_zhouyuzhimen");
                var gw = TestGateway.InstallAny(g, new AutoAnswerGateway { ModeChoice = 1 });
                var router = new GodotIntentRouter(g.PlayerActionService, g.CardManager);
                Assert.IsTrue(router.PlayCard(1, spell.UID, null, null, out string reason), reason);
                var choice = gw.LastOf(ChoiceRequest.Kind.SelectZoneCard);
                Assert.IsTrue(choice?.OptionUids.SequenceEqual(new[] { corpse.UID }) == true, "墓地候选编号");
                BtFixture.AssertStacked(g, spell);
                Assert.AreEqual(2, g.StackManager.Top.ModePicks.Count);
                if (changed)
                {
                    g.ZoneManager.MoveToHand(corpse, 1);
                    g.ZoneManager.MoveToGraveyard(corpse, 1);
                }
                int revived = 0;
                g.EffectEngine.OnActionDispatched += (_, verb) => { if (verb == ActionVerb.PutToArea) revived++; };
                Settle(g);
                Assert.AreEqual(changed ? 0 : 1, revived, "同一墓地版本至多回场一次");
                Assert.AreEqual(CardZone.Graveyard, corpse.CurrentZone, "零防御无加成，回场后再次入墓");
            }
        }

        [Scenario("SCN-BOT-PAIR-BH023-BH021")]
        public void TestPair_BH023_BH021()
        {
            for (int first = 0; first < 4; first++)
            for (int second = -1; second < 4; second++)
            {
                if (first == second) continue;
                var g = BtFixture.Game();
                var area = Area(g);
                var source = Cast(g, "BH023", area);
                var helper = Cast(g, "BH021", Area(g, 1));
                var resident = Unit(g, "BQ035", 2);
                var remote = Unit(g, "JC080", 2, 1);
                Settle(g);
                BtFixture.Action(g);
                var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendEffectMode = true });
                var router = new GodotIntentRouter(g.PlayerActionService, g.CardManager);
                router.ActivateAbility(source.UID, "BH023_3_PayFourTimeChooseUpToTwo", null, 1);
                var picks = second < 0 ? new[] { first } : new[] { first, second };
                string label = string.Join("/", picks);
                Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, gw.PendingRequestAt(0)?.RequestKind, label);
                gw.AnswerModeAt(0, first);
                gw.AnswerModeAt(0, second < 0 ? 3 : second > first ? second - 1 : second);
                Assert.AreEqual(4, gw.PendingRequestAt(0)?.NumberMax, label);
                gw.AnswerAllocationAt(0, (source.UID, 2), (helper.UID, 2));
                Assert.AreEqual(0, source.Counters.GetValueOrDefault(GameMarkers.Time));
                Assert.AreEqual(0, helper.Counters.GetValueOrDefault(GameMarkers.Time));
                Assert.AreEqual(picks.Length, g.StackManager.Top.OrderedActivationModes.Count, label);
                Settle(g);
                if (picks.Contains(2))
                    foreach (int seat in new[] { 1, 2 })
                    {
                        var req = gw.PendingRequestAt(0);
                        Assert.AreEqual(seat, req?.PlayerId, label);
                        gw.AnswerAt(0, req.OptionUids.First());
                    }
                Settle(g);
                Assert.AreEqual(0, gw.PendingCount, label);
                foreach (int seat in new[] { 1, 2 })
                    Assert.AreEqual(picks.Contains(2) ? 7 : 8, g.ZoneManager.GetZoneCards(CardZone.AssetZone, seat).Count, label);
                Assert.AreEqual(picks.Contains(3), g.AreaManager.IsAreaDestroyed(area), label);
                Assert.AreEqual(0, remote.Damage, label);
                Assert.AreEqual(picks.Contains(1) ? 1 : 0, resident.Damage, label);
                Assert.AreEqual(picks.Contains(0) ? CardZone.Deck : CardZone.AreaZone, source.CurrentZone, label);
                if (picks.Contains(0)) Assert.AreEqual(source, g.TurnManager.PeekDeckOf(1, 1)[0]);
            }
        }
    }
}
