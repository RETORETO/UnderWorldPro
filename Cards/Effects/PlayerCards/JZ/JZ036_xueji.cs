using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ036_xueji_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ036_xueji", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character), TargetRule.Make(TargetKind.Attachment),
                TargetRule.Make(TargetKind.Area),
            };
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.SacrificeMany,
                Sacrifice = new SacrificeCostSpec(),
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ036_1_BloodRitual",
                CardText = "行动：在目标角色、附属或地区上放置X个时间标志，然后若该地区有四个或更多时间标志，则毁灭该地区。",
                Timing = EffectTiming.OnSorceryCast,
                ValueExpr = "牺牲额外费用数量", AllowZeroValue = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character, KindAlt = TargetKind.Attachment,
                    SpecAlt = new TargetSpec { Kind = TargetKind.Area },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "时间标志", "$X", "目标" } },
                    new EffectAction
                    {
                        Verb = ActionVerb.DestroyArea, Args = new Array<string> { "目标所在地区" }, ThenDependent = true,
                        RequirePredicate = "目标所在地区标志至少", RequireParam = "时间标志,4",
                    },
                },
            });
        }
    }
}
