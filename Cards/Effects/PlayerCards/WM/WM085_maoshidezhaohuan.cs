using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>复用已有原语接线；人工验收状态见逐效果台账。</summary>
    public static class WM085_maoshidezhaohuan_Effects
    {
        public static void Register() => CardEffectFactory.Register("WM085_maoshidezhaohuan", Build);
        private static void Build(PlayerCardData data)
        {
            data.SecretValue = 3;
            data.ExtraCost = new ExtraCostSpec { Kind = ExtraCostKind.SacrificeMany, SacrificeCount = 4 };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM085_1_SearchAfterSacrifice", Timing = EffectTiming.OnSorceryCast,
                NeedsAreaTarget = true, Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Search, Args = new Array<string> { "类别:角色;子类别:异界", "进场", "", "牌库" } } },
            });
        }
    }
}
