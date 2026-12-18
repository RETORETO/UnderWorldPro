using Script.Enums;
using Script.Net;
using Script.Net.Godot;
using static TurnManager.TurnPhase;

namespace Script.Tests
{
    public sealed partial class BotCurvePlannerTests
    {
        private static BotBrain.PlannedAction? RenownMove(Position p, string strategy = "renown-v1") =>
            BotBrain.DecideAction(p.Snap, 1, playTargetOf: id => BotPlayProfile.Describe(p.Context.TemplateOf(id)),
                context: new BotBrain.ActionContext
                {
                    Archetype = "green-black-renown", Difficulty = BotDifficulty.Medium,
                    PlanCurve = true, PlanOptions = BotCurvePlanner.Options(strategy),
                    TemplateOf = p.Context.TemplateOf, CanEstablish = _ => true
                });

        public void TestVictoryKeepsLastHumanAnswerWithOtherBlackAsset()
        {
            var p = RacePosition();
            p.Snap.TurnCount = 3;
            p.Snap.Zones.Add(new ZoneCardRef { Uid = "bell", Zone = CardZone.CouncilZone,
                ZoneOwnerId = 2, ControllerId = 2, TemplateUid = "MSJC004_mingzhongjiaopai" });
            p.Add("a1", "BH010", CardZone.AssetZone);
            p.Add("a2", "BH007", CardZone.AssetZone);
            var murder = p.Add("murder", "JC091");
            p.Add("curse", "JC089");
            Assert.AreEqual("asset:curse", RenownMove(p, "renown-victory")?.Key);
            p.Add("spare", "JC091");
            Assert.AreEqual(0, new BotTactics(p.Snap, 1).AnswerCommitment(murder, p.Hand));
        }

        public void TestVictoryPrioritizesOnlyAffordableAnswerToDurableBody()
        {
            var p = RacePosition();
            var enemy = p.Add("priest", "JC045", CardZone.AreaZone, 2, "a");
            var murder = p.Add("murder", "JC091");
            p.Add("curse", "JC089");
            p.Add("black", "JC084", CardZone.AssetZone);
            foreach (var c in p.Hand)
                p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = c.Uid, TargetUids = new() { "priest" } });
            var t = new BotTactics(p.Snap, 1);
            Assert.IsTrue(t.AnswerCommitment(murder, p.Hand) > 0);
            Assert.IsTrue(t.AnswerPriority(murder, enemy, p.Hand) > 0);
            enemy.Damage = 1;
            Assert.IsTrue(t.AnswerPriority(murder, enemy, p.Hand) < 0);
            p.Snap.View.PlayTargets[1].NormalPlayBlocked = true;
            Assert.AreEqual(0, t.AnswerPriority(murder, enemy, p.Hand));
        }

        public void TestVictoryDistrictCombinesFameAndDetectiveWithoutStackingFame()
        {
            var p = RacePosition();
            p.Snap.Players[0].ScoreTotal = 4;
            p.Snap.AreaCards[1].TemplateUid = "DQ009_sizhezhicheng";
            p.Add("boxer", "BH007", CardZone.AreaZone, area: "a").CurrentStrength = 1;
            p.Add("extra", "BH007", CardZone.AreaZone, area: "a").CurrentStrength = 1;
            p.Add("probe", "WM015");
            var t = new BotTactics(p.Snap, 1);
            var probe = p.Context.TemplateOf("probe");
            Assert.IsTrue(t.DistrictInvestment("a", probe) >= 150);
            Assert.AreEqual(0, t.DistrictInvestment("b", probe));
            p.Snap.AreaMarks[0].P1 = 3;
            Assert.AreEqual(0, new BotTactics(p.Snap, 1).DistrictInvestment("a", probe));
        }

        public void TestVictoryCountsEarlierDistrictAndBlocksOpposingFinish()
        {
            var p = RacePosition();
            p.Add("role", "JC017");
            var role = p.Context.TemplateOf("role");
            p.Snap.AreaMarks[1].P1 = 3;
            p.Add("early", "JC017", CardZone.AreaZone, area: "a").CurrentPower = 2;
            Assert.IsTrue(new BotTactics(p.Snap, 1).DistrictInvestment("b", role) >= 150);
            p.Snap.AreaMarks[1].P1 = 0;
            p.Snap.AreaMarks[1].P2 = 3;
            p.Snap.Players[1].ScoreTotal = 4;
            p.Add("threat", "JC017", CardZone.AreaZone, 2, "b").CurrentPower = 1;
            Assert.IsTrue(new BotTactics(p.Snap, 1).DistrictInvestment("b", role) >= 150);
            p.Snap.PriorityPlayerId = 2;
            Assert.IsTrue(RenownMove(p, "renown-victory") == null);
        }

        public void TestResourceManagerNeedsCurrentStepPayment()
        {
            var p = RacePosition();
            p.Snap.Players[0].EstablishAssetCount = 0;
            p.Add("manager", "WM011", CardZone.AreaZone, area: "a");
            p.Add("green1", "BH010", CardZone.AssetZone);
            p.Add("green2", "BH007", CardZone.AssetZone);
            var activation = new ActivationAbilitySnap { SourceUid = "manager", EffectId = BotTactics.ManagerMana, Activatable = true };
            p.Snap.View.ActivationAbilities.Add(activation);
            Assert.AreEqual(PlayerIntent.Kind.Pass, RenownMove(p, "renown-resource")?.Kind);
            p.Add("detective", "WM015");
            var play = new PlayTargetSnap { SourceUid = "detective", NormalPlayBlocked = true };
            p.Snap.View.PlayTargets.Add(play);
            Assert.AreEqual(PlayerIntent.Kind.Pass, RenownMove(p, "renown-resource")?.Kind);
            play.NormalPlayBlocked = false;
            p.Snap.CurrentPhase = (int)StartPrepare;
            Assert.AreEqual(PlayerIntent.Kind.Pass, RenownMove(p, "renown-resource")?.Kind);
            p.Snap.CurrentPhase = (int)ActionFirst;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, RenownMove(p, "renown-resource")?.Kind);
            activation.Activatable = false;
            Assert.AreEqual(PlayerIntent.Kind.Pass, RenownMove(p, "renown-resource")?.Kind);
            p.Snap.Players[0].TemporaryMana = 1;
            p.Snap.Players[0].AvailableMana = 3;
            Assert.AreEqual("play:detective@a", RenownMove(p, "renown-resource")?.Key);
            p.Snap.PriorityPlayerId = 2;
            Assert.IsTrue(RenownMove(p, "renown-resource") == null);
        }

        public void TestResourceManagerShortHandStillSupportsNightEmployee()
        {
            var p = RacePosition();
            p.Add("manager", "WM011");
            p.Add("employee", "BH012");
            p.Add("green", "BH007", CardZone.AssetZone);
            p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "employee" });
            p.Snap.Players[0].EstablishAssetCount = 0;
            var move = BotBrain.DecideAction(p.Snap, 1, playTargetOf: id => BotPlayProfile.Describe(p.Context.TemplateOf(id)),
                context: new BotBrain.ActionContext
                {
                    Archetype = "green-black-renown", Difficulty = BotDifficulty.Medium,
                    PlanCurve = true, PlanOptions = BotCurvePlanner.Options("renown-resource"),
                    TemplateOf = p.Context.TemplateOf, CanDeploy = id => id == "manager"
                });
            Assert.AreEqual(PlayerIntent.Kind.DeployCovert, move?.Kind);
            Assert.AreEqual("manager", move?.Args[0]);
            Assert.AreEqual(PlayerIntent.Kind.Pass, RenownMove(p, "renown-resource")?.Kind);
            p.Snap.Players[0].EstablishAssetCount = 1;
            Assert.AreEqual("asset:manager", RenownMove(p, "renown-resource")?.Key);
        }

        public void TestResourceManagerFirstSeatAndPublicCouncil()
        {
            var p = RacePosition();
            p.Snap.TurnCount = 1;
            p.Snap.Zones.Add(new ZoneCardRef { Uid = "rival", Zone = CardZone.CouncilZone,
                ZoneOwnerId = 2, ControllerId = 2, TemplateUid = "MSJC004_mingzhongjiaopai" });
            var manager = p.Add("manager", "WM011");
            p.Add("detective", "WM015");
            var t = new BotTactics(p.Snap, 1);
            Assert.IsTrue(t.ResourcePlacement(manager, "b", p.Hand) < -100);
            p.Snap.FirstPlayerId = 2;
            Assert.IsTrue(t.ResourcePlacement(manager, "b", p.Hand) > 100);
        }

        public void TestResourceBuildBlackBeforeAnsweringAngel()
        {
            var p = RacePosition();
            p.Snap.TurnCount = 3;
            p.Add("first", "BH007", CardZone.AssetZone);
            p.Add("second", "BH010", CardZone.AssetZone);
            p.Add("angel", "JC081", CardZone.AreaZone, 2, "b");
            p.Add("end", "JZ055");
            p.Add("other", "JC084");
            var play = new PlayTargetSnap { SourceUid = "end", NormalPlayBlocked = true, TargetUids = new() { "angel" } };
            p.Snap.View.PlayTargets.Add(play);
            Assert.AreEqual("asset:other", RenownMove(p, "renown-resource")?.Key);
            play.NormalPlayBlocked = false;
            p.Snap.Players[0].EstablishAssetCount = 0;
            p.Add("ritual", "JZ054");
            Assert.AreEqual("play:end@angel", RenownMove(p, "renown-resource")?.Key);
        }

        public void TestStreetOpeningOnlyFollowsPublicCovertAndExpires()
        {
            var p = RacePosition();
            p.Snap.TurnCount = 1;
            p.Snap.CurrentPhase = (int)ActionSecond;
            p.Snap.FirstPlayerId = 2;
            var hidden = p.Add("hidden", "JC052", CardZone.AreaZone, 2, "b");
            hidden.IsHidden = hidden.IsCovert = true;
            hidden.TemplateUid = null;
            p.Add("street", "JC084");
            var black = p.Add("black", "JC086");
            var t = new BotTactics(p.Snap, 1);
            Assert.IsTrue(t.StreetOpening("b") && !t.StreetOpening("a"));
            Assert.IsTrue(t.StreetAsset(black, _ => true) > 120);
            Assert.AreEqual("asset:black", RenownMove(p)?.Key);
            black.Zone = CardZone.AssetZone;
            p.Snap.Players[0].EstablishAssetCount = 0;
            p.Snap.Players[0].AvailableMana = 1;
            Assert.AreEqual("play:street@b", RenownMove(p)?.Key);
            hidden.CovertPowerSuppressed = true;
            Assert.IsTrue(!t.StreetOpening("b"));
            hidden.CovertPowerSuppressed = false;
            p.Snap.TurnCount = 2;
            Assert.IsTrue(!t.StreetOpening("b"));
            p.Snap.TurnCount = 1;
            p.Snap.FirstPlayerId = 1;
            Assert.IsTrue(!t.StreetOpening("b"));
            p.Snap.PriorityPlayerId = 2;
            Assert.IsTrue(RenownMove(p) == null);
        }

        public void TestStreetCannotSpendOneOfTwoGreensForRider()
        {
            var p = RacePosition();
            p.Snap.TurnCount = 1;
            p.Snap.CurrentPhase = (int)ActionSecond;
            p.Snap.FirstPlayerId = 2;
            p.Add("hidden", "JC044", CardZone.AreaZone, 2, "b").IsCovert = true;
            p.Add("street", "JC084");
            var black = p.Add("black", "JC086");
            p.Add("rider", "JC014");
            p.Add("green1", "BH010");
            p.Add("green2", "BH011");
            var t = new BotTactics(p.Snap, 1);
            Assert.AreEqual(0d, t.StreetAsset(black, _ => true));
            Assert.IsTrue(t.StreetAsset(black, id => id != "green2") > 0);
        }

        public void TestRitualWaitsForLastVictimInAnotherDistrict()
        {
            var p = RacePosition();
            p.Snap.AreaMarks.Clear();
            p.Snap.TurnCount = 3;
            p.Add("black", "JC086", CardZone.AssetZone);
            p.Add("ritual", "JZ054");
            p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "ritual" });
            var angel = p.Add("angel", "JC081", CardZone.AreaZone, 2, "b");
            angel.SpiritActive = true;
            angel.MagicDomains = new() { MagicDomain.Divine };
            p.Add("guard", "JC014", CardZone.AreaZone, area: "b").CurrentStrength = 4;
            var cheap = p.Add("cheap", "JC042", CardZone.AreaZone, 2, "a");
            cheap.CurrentStrength = 1;
            p.Add("bike", "JC014", CardZone.AreaZone, area: "a").CurrentStrength = 2;
            var t = new BotTactics(p.Snap, 1);
            Assert.IsTrue(t.PreventsDamage(angel));
            Assert.AreEqual(2, t.RitualReserve(_ => 2));
            Assert.AreEqual(0, t.RitualValue());
            Assert.AreEqual(PlayerIntent.Kind.Pass, RenownMove(p)?.Kind);
            p.Snap.CurrentPhase = (int)CombatStrength;
            p.Snap.CombatAreaNo = 1;
            cheap.Zone = CardZone.Graveyard;
            Assert.AreEqual("play:ritual", RenownMove(p)?.Key);
            var request = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectPlayer,
                SourceEffectId = "JZ054_1_TargetPlayerSacrificesCharacter", OptionPlayerIds = new() { 1, 2 } };
            Assert.AreEqual(2, BotBrain.DecideChoice(request, p.Snap, 1, null, null, null, null,
                BotDifficulty.Medium, "green-black-renown", null, paymentOptions: BotPlanOptions.Renown).SelectedPlayerId);
            angel.IsCovert = true;
            Assert.AreEqual(PlayerIntent.Kind.Pass, RenownMove(p)?.Kind);
        }

        public void TestEliteCurseOnlyTargetsLethalEnemy()
        {
            var p = RacePosition();
            p.Snap.CurrentPhase = (int)ActionFirst;
            p.Snap.Players[0].EstablishAssetCount = 0;
            p.Snap.Players[0].AvailableMana = 2;
            p.Add("black", "JC086", CardZone.AssetZone);
            p.Add("curse", "JC089");
            p.Add("boxer", "BH007", CardZone.AreaZone, 1, "a").CurrentDefense = 1;
            var enemy = p.Add("enemy", "LC011", CardZone.AreaZone, 2, "b");
            enemy.CurrentDefense = 2;
            var targets = new PlayTargetSnap { SourceUid = "curse", TargetUids = new() { "boxer", "enemy" } };
            p.Snap.View.PlayTargets.Add(targets);
            Assert.AreEqual(PlayerIntent.Kind.Pass, RenownMove(p, "renown-elite")?.Kind);
            enemy.Damage = 1;
            Assert.AreEqual("play:curse@enemy", RenownMove(p, "renown-elite")?.Key);
            targets.TargetUids.Remove("enemy");
            Assert.AreEqual(PlayerIntent.Kind.Pass, RenownMove(p, "renown-elite")?.Kind);
        }

        public void TestRemovalCanDenyDrawBeforeOtherwiseLethalBattle()
        {
            var p = RacePosition();
            p.Snap.AreaMarks.Clear();
            p.Add("end", "JZ055");
            p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "end", TargetUids = new() { "angel" } });
            var eye = p.Add("angel", "JC081", CardZone.AreaZone, 2, "a");
            eye.SpiritActive = false;
            eye.CurrentStrength = 1;
            p.Add("bike", "JC014", CardZone.AreaZone, area: "a").CurrentStrength = 3;
            p.Snap.CombatAreaNo = 1;
            p.Snap.CurrentPhase = (int)PreCombat;
            Assert.AreEqual("play:end@angel", RenownMove(p)?.Key);
            p.Snap.CurrentPhase = (int)CombatInvestigation;
            Assert.AreEqual(PlayerIntent.Kind.Pass, RenownMove(p)?.Kind);
            eye.HasDamageShield = true;
            Assert.AreEqual("play:end@angel", RenownMove(p)?.Key);
        }

        public void TestBoxerPaysOnlyWhenTheFightCanChange()
        {
            var p = RacePosition();
            p.Snap.CombatAreaNo = 1;
            var boxer = p.Add("boxer", "BH007", CardZone.AreaZone, area: "a");
            boxer.CurrentStrength = 1;
            var other = p.Add("other", "JC084", CardZone.AreaZone, 2, "a");
            other.CurrentStrength = 1;
            bool Pays() => new BotTactics(p.Snap, 1).BoxerPayment("boxer");
            p.Snap.CurrentPhase = (int)StartPrepare;
            Assert.IsTrue(!Pays());
            p.Snap.CurrentPhase = (int)CombatInvestigation;
            Assert.IsTrue(Pays());
            boxer.CurrentStrength = 2;
            Assert.IsTrue(!Pays());
            other.CurrentDefense = 2;
            Assert.IsTrue(Pays());
            p.Snap.SkippedAreaContests = new() { ["a"] = 2 };
            Assert.IsTrue(!Pays());
        }
    }
}
