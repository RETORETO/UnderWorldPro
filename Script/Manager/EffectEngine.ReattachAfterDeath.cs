using System.Linq;
using System.Threading.Tasks;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private async Task RevealUntilCharacterAndReattachSourceAsync(CardInstance source)
        {
            var turn = TurnManagerRef;
            var zones = ZoneManagerRef;
            var death = _currentDeathEvent;
            int player = EffectController(source);
            if (source == null || turn == null || zones == null || death?.WasCharacter != true || player is not (1 or 2)) return;

            var revealed = CollectDeckPrefixThrough(turn, player, "类别:角色", out var character);
            if (revealed.Count == 0) return;
            var versions = revealed.Select(card => card.VersionId).ToArray();
            int generation = SettlementGeneration;
            if (HasGateway)
            {
                if (!await ConfirmPublicCardDisplayGroupAsync(revealed, player, CardZone.Deck)) return;
            }
            else
            {
                foreach (var card in revealed) RevealCardPublicly(card, player);
            }
            if (generation != SettlementGeneration || !IsCurrentDeckPrefix(turn, player, revealed, versions)) return;

            string area = death.AreaUid;
            if (character != null && !string.IsNullOrEmpty(area) && turn.AreaManagerRef?.GetSlotIndex(area) > 0)
            {
                zones.MoveToArea(character, area, player);
                if (character.CurrentZone == CardZone.AreaZone && character.ZoneDetailId == area
                    && death.DetachedAttachments?.Any(reference => reference.MatchesCurrentGraveVersion(source)) == true
                    && zones.CanAffectGraveyard(player, source.OwnerId))
                    zones.AttachAndRegister(source, character, enterTapped: true, entryControllerId: player);
            }

            turn.ShuffleDeckOf(player);
            turn.NotifyResolutionSettled();
        }
    }
}
