using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        // MulliganReport names the cards being returned. Finding the first angel takes
        // precedence even over a good pair of early draw engines.
        internal static string[] AngelMulligan(IReadOnlyList<ZoneCardRef> hand)
        {
            var keep = new HashSet<string>();
            void KeepOne(string code)
            {
                if (hand.FirstOrDefault(c => IsCard(c, code)) is { } card) keep.Add(card.Uid);
            }
            KeepOne("JC081");
            if (keep.Count != 0)
            {
                KeepOne("XG022");
                KeepOne("XQ028");
                KeepOne("LC013");
                KeepOne("XQ034");
            }
            return hand.Where(c => !keep.Contains(c.Uid)).Select(c => c.Uid).ToArray();
        }

        private bool AngelInPlay() => _cards.Any(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "JC081"));

        internal bool PreparingAngel(IReadOnlyList<ZoneCardRef> hand) =>
            (_snapshot.TurnCount < 3 || _snapshot.TurnCount == 3 && hand.Any(c => IsCard(c, "JC081"))) &&
            !AngelInPlay();

        // Use the same filter as the server, applied to this viewer's other hand cards.
        // Do not reduce the price used by the subsequent hand-selection prompt a second time.
        internal int? AngelPrice(ZoneCardRef source, PlayerCardData card, int? price,
            IReadOnlyList<ZoneCardRef> hand, Func<string, string, bool> qualifies)
        {
            if (price is not >= 0 || !MeetsLoyalty(card) || AngelInPlay()) return null;
            if (card.ExtraCost is not { Kind: ExtraCostKind.RevealHandCards } extra || qualifies == null)
                return price;
            int count = hand.Count(c => c.Uid != source.Uid && c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                !c.IsHidden && qualifies(c.Uid, extra.RevealFilter));
            return Math.Max(0, price.Value - count);
        }

        internal bool AngelOpeningPlay(ZoneCardRef card, PlayerCardData template)
        {
            if (IsCard(card, "JC081") || IsCard(card, "JC078") || IsCard(card, "XG022")) return true;
            if (IsCard(card, "LC013") || IsCard(card, "XQ034")) return !DrawBlocked(_seat) && LibraryBudget() > 0;
            return template != null && (template.CategoryFlag & CardCategory.Character) != 0 &&
                (template.Investigation > 0 || _snapshot.FirstPlayerId == _seat && template.FirstStrikeInvestigation > 0);
        }

        internal bool ProtectBeforeAngel(string target, int handSize)
        {
            var card = Find(target);
            if (card == null || card.ControllerId != _seat || card.IsHidden || card.IsCovert) return false;
            // Both training lists have 50 qualified cards. Before our third asset a shield costs
            // a hand card AND a mana. Recompute after each response, including on the opponent's step.
            int pendingAsset = _snapshot.TurnCount == 3 && _player.EstablishAssetCount != 0 ? 1 : 0;
            int leftToShow = handSize - 1 /* shield */ - 1 /* angel */ - pendingAsset;
            return leftToShow >= 6 || Template(card)?.Cost >= 3;
        }

        internal double AngelAsset(ZoneCardRef card, IReadOnlyList<ZoneCardRef> hand, bool preparing)
        {
            if (IsCard(card, "JC081") && !AngelInPlay() && !hand.Any(c => c.Uid != card.Uid && IsCard(c, "JC081")))
                return -300;
            if (!preparing) return 0;
            int white = Template(card)?.Colors.Contains(CardColor.White) == true ? 95 : 0;
            if (IsCard(card, "XG022") || IsCard(card, "XQ028"))
                return white - (hand.Any(c => c.Uid != card.Uid && c.TemplateUid == card.TemplateUid) ? 0 : 85);
            if (IsCard(card, "LC013") || IsCard(card, "XQ034")) return white - 30;
            return white;
        }
    }
}
