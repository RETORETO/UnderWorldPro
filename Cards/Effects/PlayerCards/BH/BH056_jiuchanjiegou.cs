using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH056_jiuchanjiegou_Effects
    {
        public static void Register() => CardEffectFactory.Register("BH056_jiuchanjiegou", card =>
        {
            card.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BH056_2_NonAsset";
            card.EffectDataList.Add(nonAsset);
            card.EffectDataList.Add(KeywordEffects.Marker(GameMarkers.Time, 2, "BH056_3_Time2"));
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH056_4_EndStepRemoveTimeOrAttachRevealedFacility",
                Timing = EffectTiming.OnTurnEnded,
                Scope = ZoneScope.AttachTarget,
                Forced = true,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.RemoveTimeOrRevealFacility } },
                CardText = "结束步骤强制触发：从纠缠结构上移除一个时间标志。若你无法如此做，则从你的牌库顶展示牌，直到展示出一张设施附属牌，将该牌放置进场并结附于合法目标，将其余展示的牌以随机顺序置于你的牌库底，然后在纠缠结构上放置两个时间标志。",
            });
        });
    }
}
