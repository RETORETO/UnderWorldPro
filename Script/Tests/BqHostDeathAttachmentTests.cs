using System.Linq;
using Script.Enums;
using Script.Net;

namespace Script.Tests
{
    public class BqHostDeathAttachmentTests : TestRunner
    {
        [Scenario("SCN-BQ025-HOST-DEATH-TAPPED-REATTACH-AND-VERSION-LOCK")]
        public void TestBQ025_宿主死亡展示至首位角色_来源离墓回墓只跳过重结附()
        {
            foreach (bool departed in new[] { false, true })
            {
                var game = BtFixture.Game();
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("bq025-original-host"), 1, 1);
                var attachment = BtFixture.Hand(game, "BQ025_baibianwangpai");
                Assert.IsTrue(game.TurnManager.PlayCard(1, attachment.UID, targetCardUid: host.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(host, attachment.AttachedTo);

                string area = host.ZoneDetailId;
                var nextHost = BtFixture.Hand(game, "JC125_wuzhiluren");
                var beforeMatch = BtFixture.Hand(game, "JC062_diaochadangan");
                var afterMatch = BtFixture.Hand(game, "BQ007_saixiliya");
                game.ZoneManager.MoveToDeckTop(afterMatch, 1);
                game.ZoneManager.MoveToDeckTop(nextHost, 1);
                game.ZoneManager.MoveToDeckTop(beforeMatch, 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });

                Assert.IsTrue(game.CardManager.DestroyInstance(host));
                Assert.AreEqual(CardZone.Graveyard, attachment.CurrentZone);
                Assert.IsFalse(game.StackManager.IsEmpty, "实际宿主死亡后生成普通触发");
                int detachedVersion = attachment.VersionId;
                if (departed)
                {
                    game.ZoneManager.MoveToHand(attachment, 1);
                    game.ZoneManager.MoveToGraveyard(attachment, 1);
                    Assert.AreNotEqual(detachedVersion, attachment.VersionId);
                }

                JzWmFixture.Invoke(game, "ResolveStackTop");
                for (int viewer = 1; viewer <= 2; viewer++)
                {
                    var display = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.InspectCards, display?.RequestKind);
                    Assert.AreEqual(viewer, display.PlayerId);
                    Assert.IsTrue(display.OptionUids.SequenceEqual(new[] { beforeMatch.UID, nextHost.UID }));
                    Assert.AreEqual(CardZone.Deck, nextHost.CurrentZone);
                    gateway.AnswerManyAt(0);
                }
                Assert.AreEqual(CardZone.AreaZone, nextHost.CurrentZone);
                Assert.AreEqual(area, nextHost.ZoneDetailId);
                Assert.AreEqual(CardZone.Deck, beforeMatch.CurrentZone);
                Assert.AreEqual(CardZone.Deck, afterMatch.CurrentZone);
                Assert.AreEqual(departed ? CardZone.Graveyard : CardZone.AttachedZone, attachment.CurrentZone);
                Assert.AreEqual(departed ? null : nextHost, attachment.AttachedTo);
                Assert.AreEqual(!departed, attachment.IsTapped);
            }
        }

        [Scenario("SCN-BQ025-TAPPED-AT-HOST-DEATH-AND-NO-CHARACTER")]
        public void TestBQ025_死亡时已横置不触发_没有角色则展示全库且王牌留墓地()
        {
            foreach (bool tapped in new[] { false, true })
            {
                var game = BtFixture.Game();
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("bq025-host-without-replacement"));
                var attachment = BtFixture.Hand(game, "BQ025_baibianwangpai");
                Assert.IsTrue(game.TurnManager.PlayCard(1, attachment.UID, targetCardUid: host.UID));
                JzWmFixture.Settle(game);
                foreach (var card in game.TurnManager.GetDeckOf(1).ToArray()) game.ZoneManager.MoveToExiled(card);
                var bottom = BtFixture.Hand(game, "JC009_yuandongliuhaokeyansuo");
                var top = BtFixture.Hand(game, "JC062_diaochadangan");
                game.ZoneManager.MoveToDeckTop(bottom, 1);
                game.ZoneManager.MoveToDeckTop(top, 1);
                if (tapped) attachment.SetTapped(true);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });

                Assert.IsTrue(game.CardManager.DestroyInstance(host));
                Assert.AreEqual(tapped, game.StackManager.IsEmpty);
                if (!tapped)
                {
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    for (int viewer = 1; viewer <= 2; viewer++)
                    {
                        var display = gateway.PendingRequestAt(0);
                        Assert.AreEqual(ChoiceRequest.Kind.InspectCards, display?.RequestKind);
                        Assert.IsTrue(display.OptionUids.SequenceEqual(new[] { top.UID, bottom.UID }));
                        gateway.AnswerManyAt(0);
                    }
                }
                Assert.AreEqual(CardZone.Graveyard, attachment.CurrentZone);
                Assert.IsFalse(attachment.IsTapped);
                Assert.IsTrue(game.TurnManager.GetDeckOf(1).ToHashSet().SetEquals(new[] { top, bottom }));
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }
    }
}
