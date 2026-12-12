using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public sealed class BotEffectStatisticsTests : TestRunner
    {
        public void TestDeclinedTriggerDoesNotCountAsPlayedOrResolved()
        {
            var game = BtFixture.Game();
            TestGateway.Install(game, new AutoAnswerGateway { DeclineTriggerOrder = true });
            using var stats = new BotEffectStatistics(game);
            JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("LC024"));
            var row = stats.Snapshot().Single(item => item.EffectId == "LC024_1_Predict2ThenDraw");
            Assert.AreEqual(1, row.Triggered);
            Assert.AreEqual(0, row.Enqueued);
            Assert.AreEqual(0, row.Pending);
            Assert.AreEqual(0, row.Completed);
            Assert.AreEqual(0, row.Actions.Length);
        }

        public void TestPendingTriggerFinishesOnceAndCountsOnlyDispatchedActions()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            using var stats = new BotEffectStatistics(game);
            var source = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("LC024"));
            BotEffectStatistics.EffectCount Row() =>
                stats.Snapshot().Single(row => row.EffectId == "LC024_1_Predict2ThenDraw");
            var start = Row();
            Assert.AreEqual(source.Template.UID, start.TemplateUid);
            Assert.AreEqual(1, start.Seat);
            Assert.AreEqual(1, start.Triggered);
            Assert.AreEqual(1, start.Enqueued);
            Assert.AreEqual(0, start.Actions.Length);

            JzWmFixture.Invoke(game, "ResolveStackTop");
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, request?.RequestKind);
            var waiting = Row();
            Assert.AreEqual(1, waiting.Pending);
            Assert.AreEqual(1, waiting.Suspended);
            Assert.AreEqual(0, waiting.Completed);
            Assert.AreEqual("Predict", waiting.Actions.Single().Verb);
            gateway.AnswerManyAt(0, request.OptionUids.ToArray());
            Assert.IsNull(game.StackManager.Resolving);
            var done = Row();
            Assert.AreEqual(1, done.Completed);
            Assert.AreEqual(0, done.Pending);
            Assert.AreEqual(1, done.Suspended);
            Assert.AreEqual(1, done.Actions.Single(a => a.Verb == "Predict").Dispatched);
            Assert.AreEqual(1, done.Actions.Single(a => a.Verb == "Draw").Dispatched);
            Assert.AreEqual(1, waiting.Pending, "保留的快照不随后续回包改变");
        }

        public void TestCounterspellTerminatesOriginalAndResolvesItself()
        {
            var game = BtFixture.Game();
            using var stats = new BotEffectStatistics(game);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("bot-stat-host"));
            var card = BtFixture.Hand(game, "BH013_xingyedejueyi");
            var counter = BtFixture.Hand(game, "XQ004_mochuxianshi", 2);
            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetCardUid: host.UID));
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, counter.UID, targetCardUid: card.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone);
            var stopped = stats.Snapshot().Single(row => row.TemplateUid == card.Template.UID);
            Assert.AreEqual(1, stopped.Terminated);
            Assert.AreEqual(0, stopped.Completed);
            Assert.AreEqual(0, stopped.Pending);
            var answer = stats.Snapshot().Single(row => row.EffectId == "XQ004_A_TerminateStackPlay");
            Assert.AreEqual(2, answer.Seat);
            Assert.AreEqual(1, answer.Completed);
            Assert.AreEqual(1, answer.Actions.Single(a => a.Verb == "TerminateStackPlay").Dispatched);
        }

        public void TestLostTargetIsSkippedAndClearingDoesNotCountAsTermination()
        {
            var game = BtFixture.Game();
            using var stats = new BotEffectStatistics(game);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("bot-stat-lost"));
            var card = BtFixture.Hand(game, "BH013_xingyedejueyi");
            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetCardUid: host.UID));
            game.ZoneManager.MoveToGraveyard(host, 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone);
            var lost = stats.Snapshot().Single(row => row.TemplateUid == card.Template.UID);
            Assert.AreEqual(1, lost.Skipped);
            Assert.AreEqual(0, lost.Completed);
            Assert.AreEqual(0, lost.Terminated);

            var entry = new StackEntry(1, "mode") { ModeIndex = 0, SourceCard = host, FromActivation = true };
            game.StackManager.Push(entry);
            game.StackManager.ClearAll();
            var cleared = stats.Snapshot().Single(row => row.EntryKind == "Activation");
            Assert.AreEqual("0", cleared.Modes.Single().Indices);
            Assert.AreEqual(1, cleared.Cleared);
            Assert.AreEqual(0, cleared.Terminated);
            Assert.AreEqual(0, cleared.Pending);
            stats.Dispose();
            game.StackManager.Push(entry);
            Assert.AreEqual(1, stats.Snapshot().Single(row => row.EntryKind == "Activation").Enqueued);
        }
    }
}
