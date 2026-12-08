using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH024_yuguodeshijianliu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH024_yuguodeshijianliu", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BH024_1_NonAssetIfExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Exposed, Amount = 1,
            };
            data.EffectDataList.Add(nonAsset);

            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
                TargetRule.Make(TargetKind.Attachment),
                TargetRule.Make(TargetKind.Area),
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH024_2_DuelTimeMarkersAndDestroyArea",
                Timing = EffectTiming.OnSorceryCast,
                NeedsAreaTarget = true,
                ContinueWithoutLostTarget = true,
                ContinueWithoutLostAreaTarget = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,
                    NeedsSelection = true,
                    StructuredFilter = true,
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.SecretDuel, Args = new Array<string> { "加成|自己|派系:红|+3" } },
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { GameMarkers.Time, "2", "目标" } },
                    new()
                    {
                        Verb = ActionVerb.DestroyArea,
                        Args = new Array<string> { "目标地区" },
                        RequirePredicate = "WonSecretDuelInThisEffect",
                    },
                },
                CardText = "行动：进行一次隐秘对抗。本次隐秘对抗中你所展示的【红】牌获得+3。在目标角色或附属上放置两个时间标志。若你赢得本次隐秘对抗，毁灭目标地区。",
            });
        }
    }
}
