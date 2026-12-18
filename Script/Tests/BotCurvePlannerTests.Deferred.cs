using System.Collections.Generic;
using System.Linq;
using Script.Enums;
using Script.Net;
using Script.Net.Godot;
using static CombatManager;
using Phase = TurnManager.TurnPhase;

namespace Script.Tests
{
    public sealed partial class BotCurvePlannerTests
    {
        private static BotBrain.SpareDeployment Delayed(Position p, int price = 3)
        {
            var card = p.Hand.Single(c => c.Uid == "body");
            card.IsCovert = true;
            card.Zone = CardZone.AreaZone;
            card.ZoneDetailId = "a";
            p.Snap.Players[0].AvailableMana = price + 1;
            p.Snap.View.PayableRevealUids = new() { "body" };
            p.Snap.View.BasicPaidRevealQuotes["body"] = price;
            return new BotBrain.SpareDeployment(p.Snap.TurnCount, card.Uid, "a");
        }

        private static BotBrain.PlannedAction Flex(Position p, BotBrain.SpareDeployment plan, Phase phase,
            string version = "curve-flex", string exclude = null,
            System.Action<BotBrain.PlannedAction, BotBrain.CandidateTrace[]> trace = null)
        {
            p.Snap.CurrentPhase = (int)phase;
            return BotBrain.DecideAction(p.Snap, 1, excluded: exclude == null ? null : new[] { exclude },
                playTargetOf: uid => BotPlayProfile.Describe(p.Context.TemplateOf(uid)),
                context: new BotBrain.ActionContext
                {
                    PlanCurve = true, PlanOptions = BotCurvePlanner.Options(version), Difficulty = BotDifficulty.Hard,
                    DelayedPlay = plan, TemplateOf = p.Context.TemplateOf, Trace = trace,
                    CanDeploy = uid => p.Context.TemplateOf(uid).CategoryFlag.HasFlag(CardCategory.Character),
                    CanEstablish = _ => true,
                    RevealCost = uid => p.Snap.View.BasicPaidRevealQuotes.GetValueOrDefault(uid, -1)
                }).Value;
        }

        public void TestSecondSurplusDoesNotPayForFirstPlayersTie()
        {
            var p = SurplusPosition();
            p.Snap.Players[0].AvailableMana = 4;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p, "curve-flex").Kind);
            p.Snap.FirstPlayerId = 2;
            p.Snap.CurrentPhase = (int)Phase.ActionSecond;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p, "curve-window").Kind);
            Assert.AreEqual(PlayerIntent.Kind.DeployCovert, Choose(p, "curve-flex").Kind);
            p.Snap.Players[0].TemporaryMana = 2;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p, "curve-flex").Kind);
            p.Snap.Players[0].TemporaryMana = 0;
            p.Snap.View.DeployCosts["a"] = 2;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Choose(p, "curve-flex").Kind);
            var plan = Delayed(p);
            Assert.AreEqual(3, BotTactics.ForContestForecast(p.Snap, 1, new BotBrain.ActionContext
                { PlanOptions = BotCurvePlanner.Options("curve-flex") }).DelayedReserve(plan));
            p.Snap.Players[0].AvailableMana = 3;
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Flex(p, plan, Phase.PreCombat).Kind);
        }

        public void TestSurplusDrawRechecksTieFirstPlayerAndAvailableMana()
        {
            var p = SurplusPosition();
            var plan = Delayed(p);
            var enemy = p.Add("enemy", "JC044", CardZone.AreaZone, 2, "a");
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Flex(p, plan, Phase.PreCombat).Kind);
            p.Snap.Players[0].AvailableMana = 3;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.PreCombat).Kind);
            p.Snap.Players[0].AvailableMana = 4;
            p.Snap.FirstPlayerId = 2;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.PreCombat).Kind);
            enemy.IsTapped = true;
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Flex(p, plan, Phase.PreCombat).Kind);
            p.Snap.Players[0].DrawEffectsBlocked = true;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.PreCombat).Kind);
        }

        public void TestSurplusWaitsForBattleAndSkipsUnwinnableOrSkippedContest()
        {
            var p = SurplusPosition();
            var plan = Delayed(p);
            var enemy = p.Add("enemy", "LC011", CardZone.AreaZone, 2, "a");
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.PreCombat).Kind);
            p.Snap.CombatAreaNo = 1;
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Flex(p, plan, Phase.CombatInvestigation).Kind);
            enemy.CurrentStrength = 3;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.CombatInvestigation).Kind);
            enemy.CurrentStrength = 0;
            p.Snap.SkippedAreaContests = new() { ["a"] = 1 << (int)CombatType.Strength };
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.CombatInvestigation).Kind);
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.CombatStrength).Kind);
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.CombatPower).Kind);
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.EndCleanup).Kind);
        }

        public void TestSurplusUsesPowerDeltaAndLastUnskippedWindow()
        {
            var p = RacePosition();
            p.Add("body", "JC094");
            var plan = Delayed(p, 6);
            p.Add("enemy", "JC094", CardZone.AreaZone, 2, "a");
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Flex(p, plan, Phase.PreCombat).Kind);
            p.Snap.FirstPlayerId = 2;
            p.Snap.CombatAreaNo = 1;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.PreCombat).Kind);
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.CombatInvestigation).Kind);
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Flex(p, plan, Phase.CombatStrength).Kind);
            p.Snap.SkippedAreaContests = new() { ["a"] = 1 << (int)CombatType.Strength };
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Flex(p, plan, Phase.CombatInvestigation).Kind);
            p.Snap.View.PayableRevealUids.Clear();
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.CombatStrength).Kind);
        }

        public void TestLaterAreaCanFollowSkippedPower()
        {
            var p = RacePosition();
            p.Add("body", "JC044");
            var plan = Delayed(p) with { Area = "b" };
            p.Snap.Zones.Find(c => c.Uid == "body").ZoneDetailId = "b";
            p.Snap.CombatAreaNo = 1;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.CombatStrength).Kind);
            p.Snap.SkippedAreaContests = new() { ["a"] = 1 << (int)CombatType.Power };
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Flex(p, plan, Phase.CombatStrength).Kind);
        }

        public void TestDelayedCanSwitchToMurderOnOffTurnOnlyWhenLegal()
        {
            var p = SurplusPosition();
            var plan = Delayed(p);
            p.Add("elder", "LC011", CardZone.AreaZone, 2, "a");
            p.Add("spell", "JC091");
            var play = new PlayTargetSnap { SourceUid = "spell", TargetUids = new() { "elder" } };
            p.Snap.View.PlayTargets.Add(play);
            Assert.AreEqual("play:spell@elder", Flex(p, plan, Phase.ActionSecond).Key);
            play.NormalPlayBlocked = true;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.ActionSecond).Kind);
            play.NormalPlayBlocked = false;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.ActionSecond, exclude: "play:spell@elder").Kind);
            p.Snap.Zones.Find(c => c.Uid == "elder").CurrentInvestigation = 0;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.ActionSecond).Kind);
            p.Snap.Players[0].AvailableMana = 7;
            Assert.AreEqual("play:spell@elder", Flex(p, plan, Phase.ActionSecond).Key);
        }

        public void TestStagedIntentCanChangeAfterEnemyDevelops()
        {
            var p = SurplusPosition();
            p.Add("spell", "JC091");
            var play = new PlayTargetSnap { SourceUid = "spell" };
            p.Snap.View.PlayTargets.Add(play);
            var deploy = Flex(p, null, Phase.ActionFirst);
            Assert.AreEqual("deploy:body@a", deploy.Key);
            Assert.AreEqual(Delayed(p), deploy.DelayedPlay);
            var plan = deploy.DelayedPlay;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.ActionFirst).Kind);
            p.Add("elder", "LC011", CardZone.AreaZone, 2, "a");
            play.TargetUids.Add("elder");
            string why = null;
            var choice = Flex(p, plan, Phase.ActionSecond,
                trace: (action, offers) => why = offers.First(t => t.Key == action.Key).Plan?.Decision);
            Assert.AreEqual("play:spell@elder", choice.Key);
            Assert.AreEqual("surplus-removal", why);
            p.Snap.View.PayableRevealUids.Clear();
            p.Snap.Players[0].AvailableMana = 1;
            play.NormalPlayBlocked = true;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.PreCombat).Kind);
        }

        public void TestStagedChoosesDrawBeforeRemovalOnOwnStep()
        {
            var p = SurplusPosition();
            p.Add("spell", "JC091");
            var plan = Delayed(p);
            var target = p.Add("target", "LC011", CardZone.AreaZone, 2, "a");
            target.CurrentInvestigation = 0;
            p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "spell", TargetUids = new() { "target" } });
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, plan, Phase.ActionFirst).Kind);
            target.CurrentInvestigation = 2;
            Assert.AreEqual("play:spell@target", Flex(p, plan, Phase.ActionFirst).Key);
        }

        public void TestHostSafetyChecksRealRemainingDefenseBothSides()
        {
            var p = SurplusPosition();
            var ally = p.Hand.Single();
            ally.Zone = CardZone.AreaZone;
            ally.ZoneDetailId = "a";
            p.Add("curse", "JC089");
            var play = new PlayTargetSnap { SourceUid = "curse", TargetUids = new() { "body" } };
            p.Snap.View.PlayTargets.Add(play);
            Assert.AreEqual("play:curse@body", Flex(p, null, Phase.ActionFirst, "curve-v1").Key);
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, null, Phase.ActionFirst, "curve-host").Kind);
            ally.CurrentDefense = 2;
            Assert.AreEqual("play:curse@body", Flex(p, null, Phase.ActionFirst, "curve-host").Key);
            ally.Damage = 1;
            var rival = p.Add("rival", "LC011", CardZone.AreaZone, 2, "a");
            play.TargetUids.Add("rival");
            Assert.AreEqual(PlayerIntent.Kind.Pass, Flex(p, null, Phase.ActionFirst, "curve-host").Kind);
            rival.Damage = 1;
            Assert.AreEqual("play:curse@rival", Flex(p, null, Phase.ActionFirst, "curve-host").Key);
        }
    }
}
