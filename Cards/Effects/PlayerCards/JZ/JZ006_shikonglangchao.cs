using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>复用已有原语接线；人工验收状态见逐效果台账。</summary>
    public static class JZ006_shikonglangchao_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ006_shikonglangchao", Build);
        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ006_1_BounceArea", Timing = EffectTiming.OnSorceryCast,
                NeedsAreaTarget = true, Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.BounceAreaAndClearMarkers } },
            });
        }
    }
}
