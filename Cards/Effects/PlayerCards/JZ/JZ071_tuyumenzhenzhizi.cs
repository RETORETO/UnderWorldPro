using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ071_tuyumenzhenzhizi_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ071_tuyumenzhenzhizi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ071_1_ShikigamiDiscount",
                CardText = "持续：你所打出的式神角色牌，其所需费用减少1。",
                Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    Amount = 1, Filter = "类别:角色;子类别:式神", CostScope = "打出",
                },
            });
            data.EffectDataList.Add(PredictAndSeal(false));
            data.EffectDataList.Add(PredictAndSeal(true));
        }

        private static EffectData PredictAndSeal(bool other)
            => new EffectData
            {
                EffectId = other ? "JZ071_3_ShikigamiPredictAndSeal" : "JZ071_2_SelfPredictAndSeal",
                CardText = "触发：当土御门真知子或本方式神角色进场时，预测3，然后将你的牌库顶牌封印在目标阴阳师上。",
                Timing = other ? EffectTiming.EnterTriggerOther : EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                EventCardFilter = other ? "类别:角色;子类别:式神" : "",
                EventCardRelation = other ? "本方" : "",
                EventCardExcludeSelf = other,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character, CanTargetSelf = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CurrentSubCategory }, Param = "阴阳师",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "3" } },
                    new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "牌库顶", "目标" }, ThenDependent = true },
                },
            };
    }
}

