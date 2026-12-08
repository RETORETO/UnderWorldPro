using System.Collections.Generic;
using System.Linq;
using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private readonly List<(CardInstance Card, int Turn, EffectData Trigger)> _temporaryDeathTriggers = new();

        private void GrantDeathTriggerUntilTurnEnd(EffectAction action, CardInstance source, CardInstance target)
        {
            var template = action.GrantedDeathTrigger;
            if (template == null || source == null) return;
            string filter = ArgAt(action, 0, "");
            var recipients = string.IsNullOrEmpty(filter)
                ? new[] { target }
                : ZoneManagerRef.GetZoneCards(CardZone.AreaZone, EffectController(source))
                    .Where(card => DeckSearchFilter.Matches(filter, card)).ToArray();

            foreach (var recipient in recipients.Where(CardManager.IsFaceUpAreaCharacter))
            {
                string icon = ArgAt(action, 1, "");
                if (!string.IsNullOrEmpty(icon))
                    ApplyGain(source, recipient, new Array<string> { icon, "1", "目标" }, "直到回合结束");

                var trigger = new EffectData
                {
                    EffectId = $"{template.EffectId}_{source.UID}",
                    CardText = template.CardText,
                    Timing = EffectTiming.OnCardDied,
                    Scope = ZoneScope.AreaZone,
                    EventCardMustBeSelf = true,
                    TargetIsEventCard = template.TargetIsEventCard,
                    Forced = template.Forced,
                    Target = template.Target,
                    Actions = template.Actions,
                    GrantedTriggerSourceVersion = recipient.VersionId,
                };
                _temporaryDeathTriggers.Add((recipient, CurrentTurn, trigger));
            }
        }
    }
}
