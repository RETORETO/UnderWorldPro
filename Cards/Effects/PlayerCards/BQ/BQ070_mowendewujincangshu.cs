using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ070_mowendewujincangshu_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ070_mowendewujincangshu", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ070_1_Spirit",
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
                EffectId = "BQ070_2_EnterTransferFriendlyCouncilSeal",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Seal,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.SealedOnFriendlyCouncil },
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Seal, Args = new Array<string> { "目标", "自身", "保持朝向" }, RequireSourceVersionUnchanged = true },
                },
                CardText = "进场触发：选择封印在本方秘社上的目标牌，将该牌封印在默温的无尽藏书上。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ070_3_QuickShuffleSpiritAnchorAndFlicker",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                CardCost = SpiritAnchorShuffleCost(),
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Flicker, RequireSourceVersionUnchanged = true },
                },
                CardText = "快速行动，将一张封印在本方秘社上且名为精神锚点的牌洗入其拥有者的牌库：闪烁。",
            });
        });

        internal static CardCostSpec SpiritAnchorShuffleCost() => new()
        {
            FromZone = "本方秘社封印区",
            HostSelf = false,
            Count = 1,
            Mandatory = true,
            Filter = "名称:" + BQ009_jingshenmaodian_Effects.Name,
            CostAction = new EffectAction
            {
                Verb = ActionVerb.ShuffleIntoDeck,
                Args = new Array<string> { "目标" },
            },
        };
    }
}
