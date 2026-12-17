using Script.Enums;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public sealed partial class BotCurvePlannerTests
    {
        private static Position AngelOrderPosition()
        {
            var p = ScorePosition();
            p.Snap.TurnCount = 3;
            p.Snap.Players[0].AvailableMana = 3;
            p.Add("angel", "JC081");
            p.Add("cover", "XG022");
            p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "angel" });
            p.Snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "cover" });
            for (int i = 0; i < 5; ++i) p.Add("show" + i, "JC080");
            for (int i = 0; i < 10; ++i) p.Add("deck" + i, "LC008", CardZone.Deck).IsHidden = true;
            return p;
        }

        public void TestOrderAngelReservesRevealAfterCover()
        {
            var p = AngelOrderPosition();
            string Pick() => AngelMove(p, shields: 3)?.Args[0];
            var black = p.Add("black", "JC092", CardZone.AssetZone, 2);
            black.IsHidden = true;
            Assert.AreEqual("angel", Pick());
            black.IsHidden = false;
            Assert.AreEqual("cover", Pick());
            p.Snap.Players[0].AvailableMana = 2;
            Assert.AreEqual("angel", Pick());
            p.Snap.Players[0].AvailableMana = 3;
            p.Snap.View.PlayTargets[1].NormalPlayBlocked = true;
            Assert.AreEqual("angel", Pick());
        }

        public void TestAngelTenureUsesPublicPresenceOnly()
        {
            var p = AngelOrderPosition();
            var other = p.Add("unknown", "JC080", CardZone.AreaZone, 2, "b");
            other.IsHidden = other.IsCovert = true;
            string Pick() => AngelMove(p, strategy: "angel-tenure")?.Key;
            Assert.AreEqual("play:angel@b", Pick());
            other.TemplateUid = null;
            other.CurrentInvestigation = other.CurrentStrength = 90;
            Assert.AreEqual("play:angel@b", Pick());
            p.Snap.AreaMarks[0].P1 = 1;
            p.Snap.Players[0].ScoreTotal = 5;
            Assert.AreEqual("play:angel@a", Pick());
            p.Snap.PriorityPlayerId = 2;
            Assert.IsTrue(Pick() == null);
        }

        public void TestAngelPrefersClosePowerUnlessDistrictEndsGame()
        {
            var p = AngelOrderPosition();
            var enemy = p.Add("enemy", "JC014", CardZone.AreaZone, 2, "b");
            enemy.CurrentPower = 1;
            double Score(string area) => new BotTactics(p.Snap, 1).AngelTenure(area, p.Context.TemplateOf("angel"));
            Assert.IsTrue(Score("b") > Score("a"));
            p.Snap.AreaMarks[1].P1 = 2;
            Assert.IsTrue(Score("b") < Score("a"));
            p.Snap.Players[0].ScoreTotal = 4;
            p.Add("child", "JC079", CardZone.AreaZone, area: "b");
            Assert.IsTrue(Score("b") > Score("a"));
            p.Snap.Players[0].ScoreTotal = 0;
            p.Snap.AreaMarks[1].P1 = 0;
            p.Snap.AreaMarks[1].P2 = 2;
            p.Snap.Players[1].ScoreTotal = 5;
            Assert.IsTrue(Score("b") >= 100);
        }

        public void TestAngelCoverProtectsOneResponseMana()
        {
            var p = AngelOrderPosition();
            p.Add("black", "JC092", CardZone.AssetZone, 2);
            p.Hand.Find(c => c.Uid == "show0").Zone = CardZone.Graveyard;
            p.Add("shield", "JC078");
            Assert.AreEqual("angel", AngelMove(p, strategy: "angel-cover")?.Args[0]);
            p.Snap.Players[0].AvailableMana++;
            Assert.AreEqual("cover", AngelMove(p, strategy: "angel-cover")?.Args[0]);
        }

        public void TestOrderMatutaUsesOnlyAvailableSearchBeforeAngel()
        {
            var p = AngelOrderPosition();
            var matuta = p.Add("matuta", "XG022", CardZone.AreaZone, area: "a");
            p.Add("shield", "JC078");
            var ab = new ActivationAbilitySnap { SourceUid = "matuta", EffectId = "XG022_5_TapFindShield", Activatable = true };
            p.Snap.View.ActivationAbilities.Add(ab);
            Assert.AreEqual("matuta", AngelMove(p, shields: 3)?.Args[0]);
            Assert.AreEqual("angel", AngelMove(p, shields: 1)?.Args[0]);
            ab.Activatable = false;
            Assert.AreEqual("angel", AngelMove(p, shields: 3)?.Args[0]);
            var view = new BotTactics(p.Snap, 1);
            Assert.IsTrue(view.RenewableShield(matuta.Uid, 3, p.Hand, 1));
            Assert.IsTrue(!view.RenewableShield(matuta.Uid, 1, p.Hand, 1));
            p.Snap.Players[0].AvailableMana = 1;
            Assert.IsTrue(!view.RenewableShield(matuta.Uid, 3, p.Hand, 1));
            ab.Activatable = true;
            p.Snap.PriorityPlayerId = 2;
            Assert.IsTrue(AngelMove(p, shields: 3) == null);
        }

        public void TestOrderElderAndBishopUseDifferentAreas()
        {
            var p = ScorePosition();
            var elder = p.Add("elder", "LC011");
            var bishop = p.Add("bishop", "XQ031");
            var enemy = p.Add("enemy", "JC081", CardZone.AreaZone, 2, "a");
            enemy.CurrentStrength = 10;
            double Value(ZoneCardRef card, string area) => new BotTactics(p.Snap, 1).AnglicanPlacement(card, area, p.Hand);
            Assert.IsTrue(Value(elder, "a") > Value(elder, "b"));
            enemy.CurrentInvestigation = 2;
            Assert.AreEqual(0d, Value(elder, "a"));
            Assert.AreEqual(0d, Value(bishop, "b"));
            p.Add("professor", "JC080", CardZone.AreaZone, area: "a");
            Assert.IsTrue(Value(bishop, "b") > Value(bishop, "a"));
        }

        public void TestOrderSaveProfessorAndRefillBeforeSix()
        {
            var p = AngelOrderPosition();
            foreach (var c in p.Hand) c.Zone = CardZone.Graveyard;
            var prof = p.Add("prof", "JC080");
            p.Add("other", "LC008");
            p.Add("third", "LC008");
            ReadyBook(p, "book");
            var t = new BotTactics(p.Snap, 1);
            p.Snap.TurnCount = 4;
            Assert.IsTrue(t.AnglicanReserve(prof, p.Hand) < 0);
            Assert.IsTrue(t.MeditationValue("book", 3, true) > 0);
            p.Snap.TurnCount = 5;
            Assert.AreEqual((double)BotArchetypePolicy.Hold, t.MeditationValue("book", 3, true));
        }
    }
}
