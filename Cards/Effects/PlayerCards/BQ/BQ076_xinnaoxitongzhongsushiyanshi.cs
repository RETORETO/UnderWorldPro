using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ076_xinnaoxitongzhongsushiyanshi_Effects
    {
        public const string DrawReplacementEffectId = "BQ076_2_ReplaceDrawWithOwnSeal";

        public static void Register()
            => CardEffectFactory.Register("BQ076_xinnaoxitongzhongsushiyanshi", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ076_1_SealCharacterFromGrave",
                Timing = EffectTiming.EnterTriggerOther,
                Scope = ZoneScope.AttachTarget,
                EventCardRelation = "本方",
                EventCardFilter = "类别:附属;副名:圣甲虫产业",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    Filter = "类别:角色",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new()
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "目标", "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                CardText = "触发：当一个副名为圣甲虫产业的本方附属进场时，将本方墓地中的目标角色牌封印在心脑系统重塑实验室上。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = DrawReplacementEffectId,
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AttachTarget,
                StaticEffects = new Array<StaticEffect>
                {
                    new() { Kind = StaticKind.ReplaceDrawWithOwnSealedCard, Param = DrawReplacementEffectId },
                },
                CardText = "持续：当你将抓牌时，你可以略过本次抓牌，改为将一张封印在本附属上的牌置于手中。",
            });
        }
    }
}
