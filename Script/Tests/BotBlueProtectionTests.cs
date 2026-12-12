using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public class BotBlueProtectionTests : TestRunner
    {
        private const string Blood = "JC028_A_ReturnAsBloodAttachment";
        private const string Protect = "BQ034_4_SacrificeAttachmentToTerminateTargetingCard";
        private const string Blue = "blue-dragon-feast";

        private static (GameInitializer Game, CardInstance Host, CardInstance Servant, CardInstance Enemy) Response(bool funded = false)
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("blue-protected", "吸血鬼"));
            if (funded)
            {
                var blood = BtFixture.Hand(game, "BQ040_xianxue");
                Assert.IsTrue(game.TurnManager.PlayCard(1, blood.UID, targetCardUid: host.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(host, blood.AttachedTo);
            }
            var servant = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC028_xianxuenupu"));
            JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ034_wuyumisheng"));
            JzWmFixture.Settle(game);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            var enemy = BtFixture.Hand(game, "BH034_siweitongbuyi", 2);
            Assert.IsTrue(game.TurnManager.PlayCard(2, enemy.UID, targetCardUid: host.UID));
            if (game.TurnManager.PriorityPlayerId == 2)
            {
                Assert.IsFalse(BotBrain.CanPlanAction(game.BuildSnapshotFor(1), 1));
                game.TurnManager.Pass(2);
            }
            return (game, host, servant, enemy);
        }

        private static BotBrain.PlannedAction Decide(GameInitializer game, GameSnapshot snapshot)
            => BotBrain.DecideAction(snapshot, 1, abilityIsSafe: (_, _) => false,
                playTargetOf: uid => BotPlayProfile.Describe(game.CardManager.GetInstance(uid)?.PlayerTemplate),
                context: new BotBrain.ActionContext
            {
                Archetype = Blue, Difficulty = BotDifficulty.Hard,
                TemplateOf = uid => game.CardManager.GetInstance(uid)?.PlayerTemplate,
                AbilityOf = (uid, id) => game.CardManager.GetInstance(uid)?.PlayerTemplate?.EffectDataList
                    .FirstOrDefault(effect => effect.EffectId == id),
                CanPayScoredAbilityCost = (_, _) => true,
            }).Value;

        // The fixture may draw a different legitimate response. Only spending the servant is wrong.
        private static void AssertNoConversion(GameInitializer game, GameSnapshot snapshot)
        {
            var move = Decide(game, snapshot);
            Assert.IsFalse(move.Kind == PlayerIntent.Kind.ActivateAbility && move.Args[1] == Blood);
        }

        public void TestBlueFundsProtectedHostAndActuallyTerminatesTheTargetingCard()
        {
            var (game, host, servant, enemy) = Response();
            var snapshot = game.BuildSnapshotFor(1);
            var link = snapshot.Stack.Single(step => step.EffectId == Protect).BoardChange;
            Assert.IsNotNull(link);
            Assert.AreEqual(host.UID, link.CardUid);
            Assert.AreEqual(enemy.UID, snapshot.Stack[link.CounterIndex.Value].SourceUid);
            Assert.IsTrue(snapshot.View.ActivationAbilities.Any(row => row.SourceUid == servant.UID &&
                row.EffectId == Blood && row.Activatable));
            Assert.IsTrue(snapshot.View.AbilityTargets.Any(row => row.SourceUid == servant.UID &&
                row.EffectId == Blood && row.TargetUids.Contains(host.UID)));

            var action = Decide(game, snapshot);
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, action.Kind);
            Assert.AreEqual(servant.UID, action.Args[0]);
            Assert.AreEqual(Blood, action.Args[1]);
            Assert.AreEqual(host.UID, action.Args[2]);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(servant, BtFixture.Effect(servant, action.Args[1]), host));
            Assert.AreEqual(CardZone.Graveyard, servant.CurrentZone);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(host, servant.AttachedTo);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, request?.RequestKind);
            var pay = BotBrain.DecideChoice(request, game.BuildSnapshotFor(1), 1, null,
                uid => game.CardManager.GetInstance(uid)?.PlayerTemplate, null, null, BotDifficulty.Hard, Blue, null);
            Assert.IsFalse(pay.Cancelled);
            Assert.AreEqual(servant.UID, pay.SelectedUid);
            gateway.AnswerAt(0, pay.SelectedUid);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, servant.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone);
        }

        public void TestBlueDoesNotDuplicateAnExistingPayment()
        {
            var (game, host, servant, _) = Response(funded: true);
            var snapshot = game.BuildSnapshotFor(1);
            Assert.IsTrue(snapshot.Stack.Any(step => step.EffectId == Protect && step.BoardChange?.CardUid == host.UID));
            Assert.AreEqual(0.0, new BotTactics(snapshot, 1, Blue).BloodServantReturn(servant.UID, host.UID, false));
            AssertNoConversion(game, snapshot);
        }

        public void TestBlueRequiresLivePublicCauseAndOriginalHostVersion()
        {
            var (game, host, servant, enemy) = Response();
            var snapshot = game.BuildSnapshotFor(1);
            var cause = snapshot.Stack.Single(step => step.IsCard && step.SourceUid == enemy.UID);
            cause.IntrinsicTerminationProtection = true;
            AssertNoConversion(game, snapshot);
            cause.IntrinsicTerminationProtection = false;
            cause.TerminationProtectors = new() { "active-protector" };
            AssertNoConversion(game, snapshot);
            cause.TerminationProtectors = null;
            cause.ControllerId = 1;
            Assert.AreEqual(0.0, new BotTactics(snapshot, 1, Blue).BloodServantReturn(servant.UID, host.UID, false));
            cause.ControllerId = 2;
            cause.FaceDown = true;
            Assert.AreEqual(0.0, new BotTactics(snapshot, 1, Blue).BloodServantReturn(servant.UID, host.UID, false));

            var original = game.StackManager.Entries.Single(step => step.IsCard && step.SourceCardUid == enemy.UID);
            original.PlayFaceDown = true;
            Assert.IsNull(game.BuildSnapshotFor(1).Stack.Single(step => step.EffectId == Protect).BoardChange);
            original.PlayFaceDown = false;
            host.BumpVersion();
            var stale = game.BuildSnapshotFor(1);
            Assert.IsTrue(stale.Stack.Single(step => step.EffectId == Protect).BoardChange.AlreadyInvalid);
            AssertNoConversion(game, stale);
        }
    }
}
