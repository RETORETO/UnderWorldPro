using System.Linq;
using Script.Enums;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public sealed partial class BotCurvePlannerTests
    {
        private static Position ScorePosition()
        {
            var p = RacePosition();
            p.Snap.TurnCount = 7;
            p.Snap.Players[0].AvailableMana = 7;
            p.Snap.Players[0].EstablishAssetCount = 0;
            p.Snap.Players[0].VictoryThreshold = 8;
            p.Snap.AreaCards[0].TemplateUid = p.Snap.AreaCards[1].TemplateUid = "DQ003_jingdu";
            p.Snap.AreaMarks[0].P1 = 0;
            for (int i = 0; i < 3; ++i) p.Add("asset" + i, "LC008", CardZone.AssetZone);
            return p;
        }

        private static void ReadyBook(Position p, string uid)
        {
            p.Add(uid, "XQ032", CardZone.AttachedZone).Counters = new() { ["冥想标志"] = 4 };
            p.Snap.View.ActivationAbilities.Add(new ActivationAbilitySnap
                { SourceUid = uid, EffectId = BotTactics.MeditationAbility, Activatable = true });
        }

        private static BotBrain.PlannedAction? ScoreMove(Position p) =>
            BotBrain.DecideAction(p.Snap, 1, playTargetOf: uid => BotPlayProfile.Describe(p.Context.TemplateOf(uid)),
                context: new BotBrain.ActionContext
                {
                    PlanCurve = true, PlanOptions = BotCurvePlanner.Options("angel-score"),
                    Archetype = "white-anglican", Difficulty = BotDifficulty.Hard, TemplateOf = p.Context.TemplateOf
                });

        public void TestAnglicanScoreCountsSixFiveAndFourDistrictPoints()
        {
            var p = ScorePosition();
            p.Add("lead", "LC006", CardZone.AreaZone, area: "b").CurrentPower = 3;
            p.Add("child", "JC079", CardZone.AreaZone, area: "a");
            BotTactics View() => new(p.Snap, 1);
            Assert.IsTrue(View().AnglicanFinish("a", 1)); // 3+3 and two card points
            Assert.IsTrue(!View().AnglicanFinish("a", 0));
            p.Snap.AreaCards[1].TemplateUid = "DQ007_qieernuobeili";
            Assert.IsTrue(!View().AnglicanFinish("a", 1));
            Assert.IsTrue(View().AnglicanFinish("a", 2)); // 3+2 and three
            p.Snap.AreaCards[0].TemplateUid = "DQ007_qieernuobeili";
            var second = p.Add("child2", "JC079", CardZone.AreaZone, area: "b");
            Assert.IsTrue(View().AnglicanFinish("a", 2)); // 2+2 and four
            second.IsCovert = true;
            Assert.IsTrue(!View().AnglicanFinish("a", 2));
            second.IsCovert = false;
            p.Snap.AreaCards[0].Counters = new() { [AreaManager.DestroyMarkName] = 1 };
            Assert.IsTrue(!View().AnglicanFinish("a", 2));
            p.Snap.Players[0].VictoryThreshold = 7;
            Assert.IsTrue(View().AnglicanFinish("a", 2));
            Assert.IsTrue(!View().AnglicanFinish("b", 2)); // never count b twice
        }

        public void TestProfessorThenChildThenMeditation()
        {
            var p = ScorePosition();
            p.Snap.Players[0].ScoreTotal = 3;
            p.Snap.AreaCards[1].TemplateUid = "DQ001_chenmodefeixu";
            var professor = p.Add("prof", "JC080");
            var child = p.Add("child", "JC079");
            foreach (var c in p.Hand) p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = c.Uid });
            ReadyBook(p, "book");
            Assert.AreEqual("play:prof@a", ScoreMove(p)?.Key);
            professor.Zone = CardZone.AreaZone;
            professor.ZoneDetailId = "a";
            p.Snap.Players[0].AvailableMana = 1;
            Assert.AreEqual("play:child@a", ScoreMove(p)?.Key);
            child.Zone = CardZone.AreaZone;
            child.ZoneDetailId = "a";
            p.Snap.Players[0].AvailableMana = 0;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, ScoreMove(p)?.Kind);
            p.Snap.View.ActivationAbilities[0].Activatable = false;
            Assert.AreEqual(PlayerIntent.Kind.Pass, ScoreMove(p)?.Kind);
            p.Snap.PriorityPlayerId = 2;
            Assert.IsTrue(ScoreMove(p) == null);
        }

        public void TestMeditationImmediateVictoryOverridesHold()
        {
            var p = ScorePosition();
            ReadyBook(p, "book");
            p.Add("prof", "JC080", CardZone.AreaZone, area: "a");
            var t = new BotTactics(p.Snap, 1);
            Assert.AreEqual((double)BotArchetypePolicy.Hold, t.MeditationValue("book", 4));
            Assert.IsTrue(t.MeditationValue("book", 1) > 0);
            p.Snap.Players[0].ScoreTotal = 7;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, ScoreMove(p)?.Kind);
        }

        public void TestProfessorOptionalDrawAndRenownDistinguishDistrictFromGame()
        {
            var p = ScorePosition();
            p.Add("prof", "JC080", CardZone.AreaZone, area: "a");
            var req = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectTriggerOrder,
                OptionUids = new() { "prof" }, OptionEffectIds = new() { "JC080_1_PlaceMarksOnDraw" },
                OptionDrawCounts = new() { 3 }, OptionForced = new() { false } };
            var copy = ChoiceSerializer.DeserializeRequest(ChoiceSerializer.Serialize(req)).CopyForLocal();
            bool Takes() => BotBrain.DecideChoice(copy, p.Snap, 1, null, p.Context.TemplateOf, null, null,
                BotDifficulty.Hard, "white-anglican", null, paymentOptions: BotCurvePlanner.Options("angel-score"))
                .SelectedIndices.Contains(0);
            Assert.IsTrue(!Takes());
            copy.OptionDrawCounts[0] = 1;
            Assert.IsTrue(Takes());
            p.Snap.AreaMarks[0].P1 = 2;
            copy.OptionEffectIds[0] = "JC080_0_RenownTrigger";
            Assert.IsTrue(!Takes());
            p.Snap.Players[0].ScoreTotal = 4;
            p.Add("child", "JC079", CardZone.AreaZone, area: "b");
            Assert.IsTrue(!Takes());
            p.Snap.Zones.Single(c => c.Uid == "child").ZoneDetailId = "a";
            Assert.IsTrue(Takes());
            p.Snap.Players[0].ScoreTotal = 0;
            p.Add("enemy", "JC014", CardZone.AreaZone, 2, "a").CurrentStrength = 2;
            Assert.IsTrue(Takes());
        }
    }
}
