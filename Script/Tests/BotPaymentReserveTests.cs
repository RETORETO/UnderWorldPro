using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public class BotPaymentReserveTests : TestRunner
    {
        public void TestBudgetReleasesRepeatedMaterialsWhenBacktracking()
        {
            var options = new BotTactics.WindowSpend[]
            {
                new("first", "a", 1, 12, Materials: new ActivationPaymentSnap[]
                    { new("shared", ActionVerb.Discard), new("shared", ActionVerb.Discard), new("first", ActionVerb.Discard) }),
                new("shared", "b", 1, 10),
                new("other", "c", 1, 9, Payload: "first"),
            };
            Assert.AreEqual(new BotTactics.WindowBudget(2, 19), BotTactics.PlanWindowBudget(options, 2));
        }

        public void TestMaterialChoiceKeepsOnlyCounterEvenWhenManaCostIsZero()
        {
            var counter = JzWmFixture.Load("WM", "WM008_niuqumingyun");
            var filler = new PlayerCardData { UID = "spare_for_payment", Cost = 9, CategoryFlag = CardCategory.Character };
            CardTemplateLookup.RegisterTemplate(filler);
            var quote = new ActivationAbilitySnap { SourceUid = "source", EffectId = "discard", ManaPayment = 0,
                Activatable = true, PaymentOptions = new() { new(ActivationCostSlot.Cards, 1, false, false,
                    new() { new("counter", ActionVerb.Discard), new("spare", ActionVerb.Discard) }) } };
            var snap = new GameSnapshot
            {
                FirstPlayerId = 1, PriorityPlayerId = 1, TurnCount = 2, CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst,
                Players = new() { new PlayerSnapshot { PlayerId = 1, AvailableMana = counter.Cost, EstablishAssetCount = 0 },
                    new PlayerSnapshot { PlayerId = 2, AvailableMana = 5 } },
                View = new GameViewSnap { ActivationAbilities = { quote } },
                Zones = new()
                {
                    new ZoneCardRef { Uid = "counter", ZoneOwnerId = 1, ControllerId = 1, Zone = CardZone.Hand, TemplateUid = counter.UID },
                    new ZoneCardRef { Uid = "spare", ZoneOwnerId = 1, ControllerId = 1, Zone = CardZone.Hand, TemplateUid = filler.UID },
                    new ZoneCardRef { Uid = "source", ZoneOwnerId = 1, ControllerId = 1, Zone = CardZone.CouncilZone },
                    new ZoneCardRef { Uid = "asset", ZoneOwnerId = 1, ControllerId = 1, Zone = CardZone.AssetZone, TemplateUid = "XG001_yinyaotanqiuzhe" },
                },
            };
            BotBrain.PlannedAction Decide() => BotBrain.DecideAction(snap, 1, context: new BotBrain.ActionContext
                { TemplateOf = uid => uid == "counter" ? counter : uid == "spare" ? filler : null }).Value;
            var chosen = Decide();
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, chosen.Kind);
            Assert.AreEqual("spare", chosen.ActivationMaterials[ActivationCostSlot.Cards].Single().Uid);
            quote.PaymentOptions = null;
            quote.FixedPayment = new() { new("counter", ActionVerb.Discard) };
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide().Kind, "费用虽为零，但固定支付会耗尽唯一反制");
            snap.Players[1].AvailableMana = 0;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, Decide().Kind, "没有反制窗口时允许支付");
        }

        public void TestResponseLossIncludesTapSacrificeRenownAndSubstitutes()
        {
            var tactics = new BotTactics(new GameSnapshot(), 1);
            var move = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.ActivateAbility, Args = new[] { "one", "now" } };
            var quote = new ActivationAbilitySnap { FixedPayment = new() { new("two", ActionVerb.Tap) } };
            var options = new BotTactics.WindowSpend[] {
                new("one", "stack", 0, 90, EffectId: "now"), new("two", "stack", 0, 40, EffectId: "quick"),
                new("spare", "stack", 0, 30, Renown: 1) };
            double Loss() => tactics.ResponseLoss(options, move, 0, 0, 0, 1, quote);
            Assert.AreEqual(10d, Loss());
            quote.RenownPayment = 1;
            Assert.AreEqual(40d, Loss());
            quote.FixedPayment = null;
            Assert.AreEqual(0d, Loss());
            move.SacrificeUids = new[] { "two" };
            Assert.AreEqual(40d, Loss());
        }
    }
}
