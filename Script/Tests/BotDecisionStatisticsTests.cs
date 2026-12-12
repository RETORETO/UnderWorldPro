using System.Linq;
using Script.Enums;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public sealed class BotDecisionStatisticsTests : TestRunner
    {
        private static BotDecisionStatistics Audit(GameInitializer game)
            => new(new MatchHost("audit", game, new LoopbackTransport()));

        public void TestCountsFullCandidateSetBeforeTraceLimitWithoutChangingDecision()
        {
            var game = BtFixture.Game();
            var template = JzWmFixture.Probe("audit_offer");
            for (int i = 0; i < 7; i++)
                game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(template, 1), 1);
            var snap = game.BuildSnapshotFor(1);
            using var stats = Audit(game);
            stats.BeginDecision(snap, 1);
            var hand = snap.Zones.Where(z => z.TemplateUid == template.UID).Select(z => z.Uid).ToHashSet();
            var trace = new BotBrain.CandidateTrace[0];
            BotBrain.PlannedAction Decide(bool record) => BotBrain.DecideAction(snap, 1, context: new BotBrain.ActionContext
            {
                CanEstablish = hand.Contains, TemplateOf = uid => game.CardManager.GetInstance(uid)?.PlayerTemplate,
                Trace = (_, top) => trace = top,
                ObserveCandidate = record ? stats.Candidate : null,
            }).Value;
            Assert.AreEqual(Decide(false).Key, Decide(true).Key);
            Assert.AreEqual(5, trace.Length);
            var row = stats.Actions().Single(a => a.TemplateUid == template.UID && a.Kind == "EstablishAsset");
            Assert.AreEqual(7, row.Opportunities);
            Assert.AreEqual(7, row.CandidateWindows);
            Assert.AreEqual(0, row.UnofferedOpportunities);
            Assert.AreEqual(7, stats.Cards().Single(c => c.TemplateUid == template.UID).OpeningHand);
        }

        public void TestOpportunityIsSeparateFromBlockedTargetMissingAndLowPriority()
        {
            var game = BtFixture.Game();
            using var stats = Audit(game);
            var rumor = BtFixture.Hand(game, "WM089_weijiezhimi");
            var counter = BtFixture.Hand(game, "LC008_pochu");
            var snap = game.BuildSnapshotFor(1);
            snap.PriorityPlayerId = 2;
            stats.BeginDecision(snap, 1);
            Assert.AreEqual(0, stats.Actions().Length);
            snap.PriorityPlayerId = 1;
            snap.ActionWindowLocked = true;
            stats.BeginDecision(snap, 1);
            Assert.AreEqual(0, stats.Actions().Length);
            snap.ActionWindowLocked = false;
            stats.BeginDecision(snap, 1);
            var rows = stats.Actions();
            Assert.AreEqual(1, rows.Single(a => a.Kind == "PlayCard" && a.TemplateUid == rumor.Template.UID).Blocked);
            Assert.AreEqual(1, rows.Single(a => a.Kind == "PlayCard" && a.TemplateUid == counter.Template.UID).NoTarget);
            Assert.AreEqual(1, stats.Cards().Single(c => c.TemplateUid == rumor.Template.UID).HandEntries);
        }

        public void TestDeckTransferIsNotAlwaysADrawAndDisposeStopsCounting()
        {
            var game = BtFixture.Game();
            var stats = Audit(game);
            Assert.AreEqual(1, game.TurnManager.DrawFromBottomForPlayer(1, 1, countAsDraw: false));
            Assert.AreEqual(1, stats.Cards().Sum(c => c.FromDeckToHand));
            Assert.AreEqual(0, stats.Cards().Sum(c => c.Draws));
            Assert.AreEqual(1, game.TurnManager.DrawCardsForPlayer(1, 1));
            Assert.AreEqual(1, stats.Cards().Sum(c => c.Draws));
            Assert.AreEqual(2, stats.Cards().Sum(c => c.FromDeckToHand));
            stats.Dispose();
            game.TurnManager.DrawCardsForPlayer(1, 1);
            Assert.AreEqual(1, stats.Cards().Sum(c => c.Draws));
            Assert.AreEqual(2, stats.Cards().Sum(c => c.FromDeckToHand));
        }

        public void TestChoiceReceiptUsesAuthorityAckAndMatchingRequest()
        {
            var host = new MatchHost("audit", BtFixture.Game(), new LoopbackTransport());
            host.StartServing();
            try
            {
                using var stats = new BotDecisionStatistics(host);
                var request = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.TieBreak, ForceChoice = false };
                var task = host.Gateway.RequestChoice(2, request);
                var answer = new ChoiceResult { RequestId = request.RequestId, Cancelled = true };
                string payload = ChoiceSerializer.SerializeResult(answer);
                stats.Choice(1, request, answer);
                Assert.IsTrue(host.TryHandleChoiceResult(payload, 1));
                Assert.IsFalse(task.IsCompleted);
                Assert.AreEqual(1, stats.Choices().Single().Rejected);
                stats.Choice(2, request, answer);
                host.TryHandleChoiceResult(ChoiceSerializer.SerializeResult(new ChoiceResult { RequestId = "stale" }), 2);
                Assert.IsTrue(host.TryHandleChoiceResult(payload, 2));
                var second = stats.Choices().Single(row => row.Seat == 2);
                Assert.AreEqual(1, second.Accepted);
                Assert.AreEqual(0, second.Rejected);
                Assert.AreEqual(1, second.Cancelled);
            }
            finally { host.StopServing(); }
        }
    }
}
