using System.Collections.Generic;
using System.Linq;
using Godot.Collections;
using Script.Data.Effects;
using Script.Game.Entities;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        internal static EffectData CompileOrderedActivationModeActions(EffectData effect, IReadOnlyList<EffectMode> selections)
            => selections == null ? effect : new EffectData
            {
                EffectId = effect.EffectId,
                Timing = effect.Timing,
                Scope = effect.Scope,
                Condition = effect.Condition,
                Target = effect.Target,
                Duration = effect.Duration,
                Actions = new Array<EffectAction>(selections.SelectMany(mode => mode.Actions)),
            };

        private void DealDamageToCharactersAtSourceArea(CardInstance source, int amount)
        {
            string area = SourceAreaDeclaredAsLocal(source);
            if (string.IsNullOrEmpty(area) || TurnManagerRef?.AreaManagerRef?.GetAreaInstance(area) == null
                || ZoneManagerRef == null || CM == null || amount <= 0) return;
            var characters = ZoneManagerRef.GetAllCardsInAreaIncludingAttached(area)
                .Where(card => CardManager.IsFaceUpAreaCharacter(card) && !card.IsDying).ToArray();
            TurnManagerRef.BeginTriggerBatch();
            CM.BeginDeathBatch();
            try
            {
                foreach (var character in characters) CM.DealDamageFrom(source, character, amount, false, false);
            }
            finally
            {
                CM.EndDeathBatch();
                TurnManagerRef.EndTriggerBatch();
            }
        }
    }
}
