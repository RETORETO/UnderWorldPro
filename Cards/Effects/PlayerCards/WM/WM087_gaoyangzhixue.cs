using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM087_gaoyangzhixue：本批补齐剩余明确效果，复用已验证的原语。
    /// 人工验收状态见逐效果台账。
    /// </summary>
    public static class WM087_gaoyangzhixue_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM087_gaoyangzhixue", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM087_2_WatchDeaths", Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response, NeedsAreaTarget = true, Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.TrackFriendlyDeathsUntilTurnEnd } },
            });

            // ① 非资产
            var e1 = KeywordEffects.NonAsset();
            e1.EffectId = "WM087_1_NonAsset";
            e1.CardText = "非资产";
            data.EffectDataList.Add(e1);
        }
    }
}
