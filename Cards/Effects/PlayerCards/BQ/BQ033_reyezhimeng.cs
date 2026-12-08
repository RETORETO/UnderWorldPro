using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ033_reyezhimeng_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ033_reyezhimeng", card =>
        {
            card.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.PayOneCard,
                CardPayment = BQ070_mowendewujincangshu_Effects.SpiritAnchorShuffleCost(),
            };
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ033_1_Spirit",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                CardText = "灵体",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ033_2_EnterRandomDiscard",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.Player, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Discard, Args = new Array<string> { "1", "目标玩家", "随机" } },
                },
                CardText = "进场触发：目标玩家随机弃一张手牌。",
            });
        });
    }
}
