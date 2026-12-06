using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>复用已有原语接线；人工验收状态见逐效果台账。</summary>
    public static class JZ035_siweiyanmie_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ035_siweiyanmie", Build);
        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ035_1_SacrificeAndReturnHosts", Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.SacrificeAndReturnGroup, Args = new Array<string> { "子类别:宿主" } } },
            });
        }
    }
}
