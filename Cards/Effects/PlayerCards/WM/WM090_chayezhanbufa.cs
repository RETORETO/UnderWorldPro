using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    public static class WM090_chayezhanbufa_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM090_chayezhanbufa", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM090_1_NonAsset";
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM090_2_InspectOrPredict",
                CardText = "行动：选择一项：·检视目标玩家的手牌。·检视目标暗藏者或秘密计划。·预测1。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "检视目标玩家的手牌",
                        CardText = "检视目标玩家的手牌。",
                        Target = new TargetSpec { Kind = TargetKind.Player, NeedsSelection = true },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Inspect, Args = new Array<string> { "目标玩家手牌" } },
                        },
                    },
                    new EffectMode
                    {
                        Label = "检视目标暗藏者或秘密计划",
                        CardText = "检视目标暗藏者或秘密计划。",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Covert, KindAlt = TargetKind.Attachment, NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.CovertOrFaceDownSecretPlan },
                        },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Inspect, Args = new Array<string> { "目标" } },
                        },
                    },
                    new EffectMode
                    {
                        Label = "预测1",
                        CardText = "预测1。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "1" } },
                        },
                    },
                },
            });
        }
    }
}
