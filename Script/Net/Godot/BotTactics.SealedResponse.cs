using System;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        // Known, owned cards only. After the release resolves, the ordinary
        // decision loop still needs a fresh legal quote for the response.
        internal bool CanReleaseForResponse(ZoneCardRef host, int releaseCost, Func<ZoneCardRef, bool> answers,
            Func<string, int?> quote)
        {
            if (_player == null || host == null || host.ControllerId != _seat || releaseCost < 0 || SorceryLocked) return false;
            bool Usable(ZoneCardRef c, int paid)
            {
                if (c.IsHidden || !answers(c) || Template(c) is not { } data || !MeetsLoyalty(data) ||
                    data.CannotBePlayedNormally || data.PlayFromGraveyardOnly || data.ExtraCost != null) return false;
                int price = quote?.Invoke(c.Uid) ?? data.Cost;
                return price >= 0 && paid + price <= _player.AvailableMana;
            }
            if (_cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && Usable(c, 0))) return false;
            return _cards.Any(c => c.Zone == CardZone.SealedZone && c.OwnerId == _seat &&
                c.SealedByUid == host.Uid && Usable(c, releaseCost));
        }

        internal bool CanRecoverCounter(ZoneCardRef host, int releaseCost, Func<string, int?> quote)
        {
            if (!_stack.Any(e => IsEnemy(e) && e.IsCard && !e.FaceDown && !e.PlayFaceDown &&
                !e.IntrinsicTerminationProtection && e.TerminationProtectors?.Count is not > 0 &&
                !ProjectedStack.Skipped.Contains(e) &&
                CardTemplateLookup.ResolveByUid(e.SourceTemplateUid) is PlayerCardData card &&
                card.CategoryFlag.HasFlag(CardCategory.Character) &&
                (card.Cost >= 6 || card.UID?.Split('_')[0] is "XQ031" or "XQ005"))) return false;
            return CanReleaseForResponse(host, releaseCost, c => IsCard(c, "XQ004"), quote);
        }
    }
}
