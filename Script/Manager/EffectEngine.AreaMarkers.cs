using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private void PlaceCounterOnEnemiesInAreaType(EffectAction action, CardInstance source)
        {
            var areas = TurnManagerRef?.AreaManagerRef;
            int playerId = EffectController(source);
            string marker = ArgAt(action, 0, "");
            string subtype = ArgAt(action, 2, "");
            if (areas == null || ZoneManagerRef == null || CM == null || playerId is not (1 or 2)
                || string.IsNullOrEmpty(marker) || string.IsNullOrEmpty(subtype)
                || !Script.IO.WebSafeText.TryParseInt(ArgAt(action, 1, "1"), out int count) || count < 1) return;

            var enemies = areas.GetOrderedAreaUids().Where(area => areas.AreaHasSubCategory(area, subtype))
                .SelectMany(area => ZoneManagerRef.GetZoneCards(CardZone.AreaZone, 3 - playerId, area))
                .Where(card => !card.IsDying && (card.IsCovert || (card.EffectiveCategoryFlag & CardCategory.Character) != 0))
                .ToList();
            TurnManagerRef.BeginTriggerBatch();
            try
            {
                foreach (var enemy in enemies)
                    CM.AddCounter(enemy, marker, count, placementActorId: playerId);
            }
            finally
            {
                TurnManagerRef.EndTriggerBatch();
            }
        }
    }
}
