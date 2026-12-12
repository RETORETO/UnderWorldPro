using System.Collections.Generic;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    public sealed class BotExplorationTests : TestRunner
    {
        private static GameSnapshot Window(string code)
        {
            return new GameSnapshot
            {
                TurnCount = 3, FirstPlayerId = 1, PriorityPlayerId = 1,
                CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst,
                Players = new() { new PlayerSnapshot { PlayerId = 1, AvailableMana = 5 }, new PlayerSnapshot { PlayerId = 2 } },
                View = new GameViewSnap { ViewerPlayerId = 1, PlayTargets = { new PlayTargetSnap { SourceUid = "goal" } } },
                Zones = new() { new ZoneCardRef { Uid = "goal", Zone = CardZone.Hand, ZoneOwnerId = 1,
                    OwnerId = 1, ControllerId = 1, TemplateUid = code + "_test" } },
            };
        }

        private static PlannedAction Pass => new() { Kind = Kind.Pass, Key = "pass", Args = System.Array.Empty<string>() };
        private static PlannedAction Play(string area, string card = null) => new()
        {
            Kind = Kind.PlayCard, Args = new[] { "goal", area, card }, Key = "play:goal@" + (area ?? card),
        };

        public void TestWM008OnlyRespondsToProjectedUnprotectedEnemySpell()
        {
            var snap = Window("WM008");
            var brain = new BotExplorationPolicy("WM008", true);
            var victim = new StackEntrySnap { IsCard = true, ControllerId = 2, SourceUid = "victim",
                Kind = (int)ResolveKind.EventToGraveyard };
            snap.Stack.Add(victim);
            var choices = new List<(PlannedAction, double)> { (Pass, 0), (Play(null, "victim"), -99) };
            bool Selected() => brain.Select(snap, 1, Pass, choices).Kind == Kind.PlayCard;
            Assert.IsFalse(Selected(), "服务端没给目标");
            snap.View.PlayTargets[0].TargetUids.Add("victim");
            victim.ControllerId = 1;
            Assert.IsFalse(Selected());
            victim.ControllerId = 2;
            victim.PlayFaceDown = true;
            Assert.IsFalse(Selected());
            victim.PlayFaceDown = false;
            victim.IntrinsicTerminationProtection = true;
            Assert.IsFalse(Selected());
            victim.IntrinsicTerminationProtection = false;
            victim.TerminationProtectors = new() { "guard" };
            Assert.IsFalse(Selected());
            victim.TerminationProtectors = null;
            snap.ActionWindowLocked = true;
            Assert.IsFalse(Selected());
            snap.ActionWindowLocked = false;
            snap.PriorityPlayerId = 2;
            Assert.IsFalse(Selected());
            snap.PriorityPlayerId = 1;
            Assert.IsTrue(Selected());
            Assert.IsFalse(Selected(), "只干预第一次目标提交");
        }

        public void TestXQ033UsesFinalIconsAndDoesNotInspectHiddenTargets()
        {
            var snap = Window("XQ033");
            snap.AreaCards.Add(new ZoneCardRef { Uid = "A" });
            snap.AreaCards.Add(new ZoneCardRef { Uid = "B" });
            var member = new ZoneCardRef { Uid = "body", ZoneDetailId = "B", ControllerId = 2,
                Zone = CardZone.AttachedZone, CategoryFlagOverride = (int)CardCategory.Character,
                CurrentStrength = 2, FinalIconCounts = new() { ["战斗"] = 0 } };
            snap.Zones.Add(member);
            var choices = new List<(PlannedAction, double)> { (Pass, 0), (Play("A"), 99), (Play("B"), 1) };
            var policy = new BotExplorationPolicy("XQ033", true);
            string Pick() => policy.Select(snap, 1, Pass, choices).Key;
            Assert.AreEqual("pass", Pick());
            member.FinalIconCounts["先手战斗"] = 1;
            member.IsHidden = true;
            Assert.AreEqual("pass", Pick());
            member.IsHidden = false;
            member.IsCovert = true;
            Assert.AreEqual("pass", Pick());
            member.IsCovert = false;
            member.CategoryFlagOverride = (int)CardCategory.Attachment;
            Assert.AreEqual("pass", Pick());
            member.CategoryFlagOverride |= (int)CardCategory.Character;
            Assert.AreEqual("play:goal@B", Pick());
        }

        public void TestExplorerRequiresPairAndForbidsCalibrationAndHigherDifficulty()
        {
            var pair = "--bot-pair=yellow-white-spells,white-anglican";
            var probe = "--bot-explore=WM008";
            Assert.IsNotNull(TestRunOptions.Parse(new[] { probe }).Error);
            Assert.IsNotNull(TestRunOptions.Parse(new[] { pair, probe, "--bot-calibration" }).Error);
            Assert.IsNotNull(TestRunOptions.Parse(new[] { pair, probe, "--bot-difficulty=hard" }).Error);
            Assert.IsNotNull(TestRunOptions.Parse(new[] { pair, "--bot-explore-seat=2" }).Error);
            Assert.IsNotNull(TestRunOptions.Parse(new[] { pair, "--bot-explore=../bad" }).Error);
            Assert.IsNull(TestRunOptions.Parse(new[] { pair, probe, "--bot-explore-seat=2" }).Error);
            Assert.IsNull(TestRunOptions.Parse(new[] { pair }).ExploreCard);
        }

        public void TestNoExplorationInNormalContextOrUnrequestedMulligan()
        {
            var snap = Window("WM008");
            var other = new ZoneCardRef { Uid = "other", Zone = CardZone.Hand, ZoneOwnerId = 1, TemplateUid = "XQ033_test" };
            snap.Zones.Add(other);
            var normal = new[] { "goal" };
            Assert.IsNull(new ActionContext().Exploration);
            Assert.AreEqual("goal", new BotExplorationPolicy("WM008", false).Mulligan(snap.Zones, normal)[0]);
            Assert.AreEqual("other", new BotExplorationPolicy("WM008", true).Mulligan(snap.Zones, normal)[0]);
        }
    }
}
