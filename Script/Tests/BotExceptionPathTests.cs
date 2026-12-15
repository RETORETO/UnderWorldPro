using System.Collections.Generic;
using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    public sealed class BotExceptionPathTests : TestRunner
    {
        private static CardInstance Hand(GameInitializer g, string code, int seat = 1)
            => BtFixture.Hand(g, ChoiceSpecTextSource.LoadByCardId(code).UID, seat);
        private static void Idle(GameInitializer g)
        {
            Assert.IsTrue(g.StackManager.IsEmpty, "没有遗留堆叠");
            Assert.IsFalse(g.TurnManager.IsAtomicLocked, "没有遗留原子锁");
        }

        public void TestRecovery_InvalidBatchMustRetryWithoutPartialDiscard()
        {
            foreach (string mode in new[] { "duplicate", "short", "extra", "foreign", "cancel", "reenter" })
            {
                var g = BtFixture.Game();
                var tm = g.TurnManager;
                foreach (var h in tm.GetHandOf(1)) g.ZoneManager.MoveToExiled(h);
                foreach (var h in tm.GetHandOf(2)) g.ZoneManager.MoveToExiled(h);
                var cards = Enumerable.Range(0, 4).Select(_ => Hand(g, "JC125")).ToArray();
                var enemy = Hand(g, "JC125", 2);
                tm.HandLimit = 2;
                var gate = TestGateway.InstallAny(g, new PendingGateway());
                int before = tm.TurnCount;
                tm.EnterPhase(TurnManager.TurnPhase.EndRecover);
                Assert.AreEqual(2, gate.PendingRequestAt(0)?.NumberMin ?? -1);
                Assert.IsTrue(tm.IsAtomicLocked);
                string a = cards[0].UID, b = cards[1].UID;
                switch (mode)
                {
                    case "duplicate": gate.AnswerManyAt(0, a, a); break;
                    case "short": gate.AnswerManyAt(0, a); break;
                    case "extra": gate.AnswerManyAt(0, a, b, cards[2].UID); break;
                    case "foreign": gate.AnswerManyAt(0, a, enemy.UID); break;
                    case "cancel": gate.CancelAt(0); break;
                    case "reenter":
                        g.ZoneManager.MoveToGraveyard(cards[0], 1);
                        g.ZoneManager.MoveToHand(cards[0], 1);
                        gate.AnswerManyAt(0, a, b);
                        break;
                }
                Assert.AreEqual(4, tm.GetHandOf(1).Count, mode + " 无效回包不应提前弃牌");
                Assert.AreEqual(before, tm.TurnCount, mode);
                Assert.AreEqual(1, gate.PendingCount);
                Assert.AreEqual(2, gate.PendingRequestAt(0)?.NumberMin ?? -1);
                gate.AnswerManyAt(0, cards[2].UID, cards[3].UID);
                Assert.AreEqual(0, gate.PendingCount);
                Assert.AreEqual(before + 1, tm.TurnCount);
                Assert.IsTrue(cards.Take(2).All(c => c.CurrentZone == CardZone.Hand));
                Assert.IsTrue(cards.Skip(2).All(c => c.CurrentZone == CardZone.Graveyard));
                Assert.AreEqual(CardZone.Hand, enemy.CurrentZone);
                Idle(g);
            }
        }

        public void TestRecovery_BothPlayersAndExposureZeroLimit()
        {
            var g = BtFixture.Game();
            var tm = g.TurnManager;
            var gate = TestGateway.InstallAny(g, new PendingGateway());
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 9);
            for (int i = 0; i < 3; i++) Hand(g, "JC125", 2);
            var left = tm.GetHandOf(1);
            var right = tm.GetHandOf(2);
            Assert.IsTrue(left.Count > 0 && right.Count > 7);
            tm.EnterPhase(TurnManager.TurnPhase.EndRecover);
            Assert.AreEqual(1, gate.PendingRequestAt(0).PlayerId);
            Assert.AreEqual(left.Count, gate.PendingRequestAt(0).NumberMin);
            gate.AnswerManyAt(0, left.Select(c => c.UID).ToArray());
            Assert.AreEqual(0, tm.GetHandOf(1).Count);
            Assert.AreEqual(2, gate.PendingRequestAt(0).PlayerId);
            gate.AnswerManyAt(0, right.Skip(7).Select(c => c.UID).ToArray());
            Assert.AreEqual(7, tm.GetHandOf(2).Count);
            Assert.AreEqual(0, gate.PendingCount);
            Idle(g);
        }

        private static void HiddenOnly(string code)
        {
            foreach (int seat in new[] { 1, 2 })
            {
                var g = BtFixture.Game();
                var tm = g.TurnManager;
                tm.FirstPlayerId = tm.PriorityPlayerId = seat;
                var card = Hand(g, code, seat);
                int before = g.PlayerManager.GetAvailableMana(seat), version = card.VersionId;
                Assert.IsFalse(g.PlayerActionService.PlayCard(seat, card.UID, Area(g)), code);
                Assert.AreEqual(CardZone.Hand, card.CurrentZone);
                Assert.AreEqual(version, card.VersionId);
                Assert.AreEqual(before, g.PlayerManager.GetAvailableMana(seat));
                Assert.IsTrue(g.PlayerManager.HasDeployCovertCharge(seat));
                Idle(g);
                Assert.IsTrue(g.PlayerActionService.DeployCovert(seat, card.UID, Area(g)), code);
                Settle(g);
                Assert.IsTrue(card.IsCovert && card.CurrentZone == CardZone.AreaZone);
                Assert.IsFalse(g.PlayerManager.HasDeployCovertCharge(seat));
                Idle(g);
            }
        }

        public void TestJZ026_HandPlayDeniedCovertAllowed() => HiddenOnly("JZ026");
        public void TestJZ068_HandPlayDeniedCovertAllowed() => HiddenOnly("JZ068");
        public void TestLC002_HandPlayDeniedCovertAllowed() => HiddenOnly("LC002");

        public void TestWrongSeat_NoAssetCovertPlayOrChargeSpent()
        {
            foreach (int actor in new[] { 1, 2 })
            {
                var g = BtFixture.Game();
                var tm = g.TurnManager;
                tm.FirstPlayerId = tm.PriorityPlayerId = 3 - actor;
                var card = Hand(g, "JC125", actor);
                int charge = g.PlayerManager.GetEstablishAssetCount(actor);
                int mana = g.PlayerManager.GetAvailableMana(actor);
                Assert.IsFalse(g.PlayerActionService.EstablishAsset(actor, card.UID));
                Assert.IsFalse(g.PlayerActionService.DeployCovert(actor, card.UID, Area(g)));
                Assert.IsFalse(g.PlayerActionService.PlayCard(actor, card.UID, Area(g)));
                Assert.AreEqual(charge, g.PlayerManager.GetEstablishAssetCount(actor));
                Assert.IsTrue(g.PlayerManager.HasDeployCovertCharge(actor));
                Assert.AreEqual(CardZone.Hand, card.CurrentZone);
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(actor));
                Idle(g);
            }
        }

        public void TestCQ027_InvalidSacrificesAreAtomic()
        {
            foreach (string mode in new[] { "short", "duplicate", "enemy", "gone", "excess", "valid" })
            {
                var g = BtFixture.Game();
                var source = BtFixture.Grave(g, ChoiceSpecTextSource.LoadByCardId("CQ027"));
                var cost = Enumerable.Range(0, 4).Select(i => Field(g, Probe("pay"+i))).ToArray();
                var enemy = Field(g, Probe("enemy"), 2);
                var ids = cost.Take(3).Select(c => c.UID).ToList();
                switch (mode)
                {
                    case "short": ids.RemoveAt(2); break;
                    case "duplicate": ids[2] = ids[0]; break;
                    case "enemy": ids[2] = enemy.UID; break;
                    case "gone": g.ZoneManager.MoveToHand(cost[2], 1); break;
                    case "excess": ids.Add(cost[3].UID); break;
                }
                var versions = cost.Select(c => c.VersionId).ToArray();
                var effect = BtFixture.Effect(source, "CQ027_5_GraveyardActionSacrificeThree");
                bool ok = g.EffectEngine.ActivateAbility(source, effect, null, -1, null, Area(g),
                    null, null, null, null, -1, ids);
                Assert.AreEqual(mode == "valid", ok, mode);
                if (ok)
                {
                    Assert.IsTrue(cost.Take(3).All(c => c.CurrentZone == CardZone.Graveyard));
                    BtFixture.AssertStacked(g, source);
                    Settle(g);
                    Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
                }
                else
                {
                    Assert.IsTrue(cost.Select(c => c.VersionId).SequenceEqual(versions), mode + " 不得先扣一部分");
                    Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
                }
                Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, cost[3].CurrentZone);
                Idle(g);
            }
        }

        public void TestCQ027_PendingPaymentPinsSourceAndVictims()
        {
            foreach (string mode in new[] { "cancel", "short", "victim", "source", "unselected", "valid" })
            {
                var g = BtFixture.Game();
                var source = BtFixture.Grave(g, ChoiceSpecTextSource.LoadByCardId("CQ027"));
                var victims = Enumerable.Range(0, 3).Select(i => Field(g, Probe("offer" + i))).ToArray();
                var other = Field(g, Probe("unselected"));
                var gate = TestGateway.InstallAny(g, new PendingGateway());
                var action = g.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                    "CQ027_5_GraveyardActionSacrificeThree", null, -1);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gate.PendingRequestAt(0)?.RequestKind);
                gate.AnswerAt(0, Area(g));
                Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, gate.PendingRequestAt(0)?.RequestKind);
                Assert.IsTrue(g.TurnManager.IsAtomicLocked);
                if (mode == "unselected") g.ZoneManager.MoveToHand(other, 1);
                if (mode == "victim")
                {
                    g.ZoneManager.MoveToHand(victims[0], 1);
                    g.ZoneManager.MoveToArea(victims[0], Area(g), 1);
                }
                if (mode == "source")
                {
                    g.ZoneManager.MoveToHand(source, 1);
                    g.ZoneManager.MoveToGraveyard(source, 1);
                }
                if (mode == "cancel") gate.CancelAt(0);
                else gate.AnswerManyAt(0, victims.Take(mode == "short" ? 2 : 3).Select(c => c.UID).ToArray());
                Assert.IsTrue(action.IsCompleted, mode);
                bool valid = mode is "valid" or "unselected";
                Assert.AreEqual(valid, action.GetAwaiter().GetResult(), mode);
                Assert.AreEqual(0, gate.PendingCount);
                TestGateway.Install(g);
                Settle(g);
                Assert.IsTrue(victims.All(c => c.CurrentZone == (valid ? CardZone.Graveyard : CardZone.AreaZone)));
                Assert.AreEqual(valid ? CardZone.AreaZone : CardZone.Graveyard, source.CurrentZone);
                Idle(g);
            }
        }

        public void TestJC093_SingleSacrificeCannotSubstituteNewVersion()
        {
            foreach (bool changed in new[] { false, true })
            {
                var g = BtFixture.Game();
                var host = Field(g, Probe("host"));
                var pay = Field(g, Probe("payment"));
                var attachment = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JC093"), 1);
                g.ZoneManager.AttachAndRegister(attachment, host);
                var gate = TestGateway.InstallAny(g, new PendingGateway());
                var action = g.TurnManager.ActivateAbilityWithChoicesAsync(1, attachment.UID,
                    "JC093_1_SacrificeGrantHostBladeStar", null, -1);
                Assert.IsTrue(gate.PendingRequestAt(0)?.OptionUids.Contains(pay.UID) == true);
                if (changed)
                {
                    g.ZoneManager.MoveToHand(pay, 1);
                    g.ZoneManager.MoveToArea(pay, Area(g), 1);
                }
                gate.AnswerAt(0, pay.UID);
                Assert.IsTrue(action.IsCompleted);
                Assert.AreEqual(!changed, action.GetAwaiter().GetResult());
                Settle(g);
                Assert.AreEqual(changed ? CardZone.AreaZone : CardZone.Graveyard, pay.CurrentZone);
                Assert.AreEqual(changed ? 0 : 1, IconCountRule.CountOnCard(host, "黑刀"));
                Idle(g);
            }
        }

        public void TestJC075_InsufficientManaAndLostTargetAfterPayment()
        {
            foreach (int mana in new[] { 0, 1, 2 })
            foreach (bool changed in new[] { false, true })
            {
                var g = BtFixture.Game();
                var source = Field(g, ChoiceSpecTextSource.LoadByCardId("JC075"));
                var target = Field(g, Probe("rescue"));
                foreach (var asset in g.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).ToArray()) asset.SetTapped(true);
                if (mana > 0) g.PlayerManager.GrantTemporaryMana(1, mana);
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
                bool ok = g.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, "JC075_2_ReturnAlly",
                    target.UID, -1).GetAwaiter().GetResult();
                Assert.AreEqual(mana == 2, ok);
                if (ok)
                {
                    BtFixture.AssertStacked(g, source);
                    if (changed)
                    {
                        g.ZoneManager.MoveToHand(target, 1);
                        g.ZoneManager.MoveToArea(target, Area(g), 1);
                    }
                    Settle(g);
                }
                Assert.AreEqual(ok, source.IsTapped);
                Assert.AreEqual(ok ? 0 : mana, g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(ok && !changed ? CardZone.Hand : CardZone.AreaZone, target.CurrentZone);
                Idle(g);
            }
        }

        public void TestXQ049_CounterChainAndStaleGraveObject()
        {
            foreach (int counters in new[] { 0, 1, 2 })
            foreach (bool changed in new[] { false, true })
            {
                var g = BtFixture.Game();
                var target = BtFixture.Grave(g, ChoiceSpecTextSource.LoadByCardId("JC125"));
                var spell = Hand(g, "XQ049");
                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, null, target.UID), g.TurnManager.LastPlayDenyReason);
                if (counters > 0)
                {
                    BtFixture.Response(g, ChoiceSpecTextSource.LoadByCardId("WM008").UID, spell);
                    var counter = g.StackManager.Top.SourceCardUid;
                    if (counters == 2)
                    {
                        var reply = Hand(g, "WM008");
                        g.TurnManager.PriorityPlayerId = 1;
                        Assert.IsTrue(g.TurnManager.PlayCard(1, reply.UID, null, counter), g.TurnManager.LastPlayDenyReason);
                    }
                }
                Assert.AreEqual(counters + 1, g.StackManager.Entries.Count);
                if (changed)
                {
                    g.ZoneManager.MoveToHand(target, 1);
                    g.ZoneManager.MoveToGraveyard(target, 1);
                }
                int hand = g.TurnManager.GetHandOf(1).Count;
                bool complete = !changed && counters != 1;
                Settle(g);
                Assert.AreEqual(complete ? CardZone.Deck : CardZone.Graveyard, target.CurrentZone);
                Assert.AreEqual(hand + (complete ? 1 : 0), g.TurnManager.GetHandOf(1).Count);
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                Idle(g);
            }
        }
    }
}
