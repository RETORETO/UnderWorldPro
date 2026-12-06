using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG044_jielei_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG044_jielei", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            var guard = KeywordEffects.Guard(2);
            guard.EffectId = "XG044_2_Guard";
            guard.Scope = ZoneScope.AttachTarget;
            data.EffectDataList.Add(guard);
        }
    }
}
