using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG014_xiumiezhe_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG014_xiumiezhe", Build);

        private static void Build(PlayerCardData data)
        {
            var confusion = KeywordEffects.Confusion();
            confusion.EffectId = "XG014_1_Confusion";
            confusion.CardText = "混乱";
            data.EffectDataList.Add(confusion);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG014_2_SpiritIfSecret", Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                CardText = "【隐秘】灵体",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = "隐秘", Amount = 1 },
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 } },
            });
            var marker = KeywordEffects.Marker("时间标志", 1, "XG014_3_TimeMarker");
            marker.CardText = "时间标志1";
            data.EffectDataList.Add(marker);
            data.ExtraCost = new ExtraCostSpec { Kind = ExtraCostKind.DynamicDiscount, DiscountExpr = "乘算:2:计数:已毁灭地区" };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG014_5_DisasterPlacesPower", Timing = EffectTiming.OnCardPlayed,
                CardText = "触发：当你打出一张灾难牌时，在目标已毁灭地区上放置一个势力标志。",
                EventCardFilter = "子类别:灾难", EventCardRelation = "本方",
                AreaTargetDestroyedOnly = true,
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1", "", "目标地区" } },
                },
            });
        }
    }
}
