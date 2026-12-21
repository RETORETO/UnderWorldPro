using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using static TurnManager.TurnPhase;

namespace Script.Tests
{
    public sealed partial class BotCurvePlannerTests
    {
        private static BotBrain.PlannedAction? AngelMove(Position p, bool candidate = true, int? shields = null, string strategy = null)
        {
            var templates = p.Context.TemplateOf;
            return BotBrain.DecideAction(p.Snap, 1, playTargetOf: uid => BotPlayProfile.Describe(templates(uid)),
                context: new BotBrain.ActionContext
                {
                    PlanCurve = candidate, SubmittedShields = shields,
                    PlanOptions = BotCurvePlanner.Options(strategy ?? (shields.HasValue ? "angel-order" : candidate ? "angel-v1" : "baseline")),
                    Archetype = "white-anglican", Difficulty = BotDifficulty.Hard, TemplateOf = templates,
                    CanEstablish = _ => true, CanDeploy = _ => true,
                    QualifiesForReveal = (uid, filter) => CostModFilter.Matches(filter,
                        new CardInstance(templates(uid), uid), templates(uid).CardName, templates(uid).Organization)
                });
        }

        public void TestAngelRedrawWithoutMatutaOrAngel()
        {
            var p = new Position();
            p.Snap.CurrentPhase = (int)Mulligan;
            p.Add("matuta", "XG022");
            p.Add("eye", "XQ028");
            for (int i = 0; i < 5; ++i) p.Add("cost" + i, "LC008");
            Assert.AreEqual(7, AngelMove(p)?.Args.Length);
            Assert.IsTrue(AngelMove(p, false)?.Args.Length < 7);
            p.Hand.First().Zone = CardZone.Graveyard;
            p.Add("angel", "JC081");
            var returned = AngelMove(p).Value.Args;
            Assert.IsTrue(!returned.Contains("angel") && !returned.Contains("eye"));
        }

        public void TestAngelPriceRequiresThreeWhiteAndOtherVisibleQualifyingCards()
        {
            var p = new Position();
            p.Snap.TurnCount = 3;
            p.Snap.Players[0].EstablishAssetCount = 0;
            p.Snap.Players[0].AvailableMana = 1;
            p.Add("angel", "JC081");
            p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "angel" });
            for (int i = 0; i < 2; ++i) p.Add("asset" + i, "JC078", CardZone.AssetZone);
            for (int i = 0; i < 5; ++i) p.Add("hand" + i, "JC080");
            p.Add("fire", "BQ108");
            p.Add("other", "JC080", CardZone.Hand, 2).IsHidden = true;
            bool Plays() => AngelMove(p)?.Key?.StartsWith("play:angel@") == true;
            Assert.IsTrue(!Plays());
            p.Add("asset2", "JC078", CardZone.AssetZone);
            Assert.IsTrue(!Plays());
            p.Add("response", "LC013");
            Assert.IsTrue(Plays());
            Assert.IsTrue(AngelMove(p, false)?.Key?.StartsWith("play:angel@") != true);
            p.Snap.Players[0].AvailableMana = 0;
            Assert.IsTrue(!Plays());
            p.Add("inspiration", "XQ034");
            Assert.IsTrue(Plays());
            p.Snap.PriorityPlayerId = 2;
            Assert.IsTrue(AngelMove(p) == null);
        }

        public void TestAngelAssetsAndShieldBudgetExpireOnLanding()
        {
            var p = new Position();
            var angel = p.Add("angel", "JC081");
            var cheap = p.Add("matuta", "XG022", CardZone.AreaZone, area: "a");
            p.Add("white", "LC008");
            p.Snap.Players[0].AvailableMana = 0;
            Assert.AreEqual("asset:white", AngelMove(p)?.Key);
            var tactics = new BotTactics(p.Snap, 1);
            Assert.IsTrue(tactics.PreparingAngel(p.Hand));
            Assert.IsTrue(!tactics.ProtectBeforeAngel(cheap.Uid, 7));
            p.Snap.TurnCount = 3;
            Assert.IsTrue(tactics.ProtectBeforeAngel(cheap.Uid, 9));
            Assert.IsTrue(!tactics.ProtectBeforeAngel(cheap.Uid, 8));
            p.Snap.Players[0].EstablishAssetCount = 0;
            Assert.IsTrue(tactics.ProtectBeforeAngel(cheap.Uid, 8));
            Assert.IsTrue(!tactics.AngelOpeningPlay(p.Hand.Last(), p.Context.TemplateOf("white")));
            angel.Zone = CardZone.AreaZone;
            angel.ZoneDetailId = "a";
            Assert.IsTrue(!tactics.PreparingAngel(p.Hand));
        }

        public void TestMatutaUsesSubmittedCopiesWithoutReadingLibrary()
        {
            var p = new Position();
            p.Snap.TurnCount = 3;
            p.Add("matuta", "XG022", CardZone.AreaZone, area: "a");
            p.Add("shield", "JC078");
            for (int i = 0; i < 8; ++i) p.Add("d" + i, "LC008", CardZone.Deck).IsHidden = true;
            var tactics = new BotTactics(p.Snap, 1, "white-anglican", BotOpponentInfo.Visible(p.Snap, 1, BotDifficulty.Hard));
            Assert.IsTrue(tactics.SearchShield("matuta", true, 3) > 0);
            Assert.AreEqual(0d, tactics.SearchShield("matuta", true, 1));
            Assert.AreEqual(0d, tactics.SearchShield("matuta", true, 3, remaining: 0));
            Assert.IsTrue(tactics.SearchShield("matuta", true, 1, remaining: 1) > 0);
        }
    }
}
