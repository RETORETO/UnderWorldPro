using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG015_wuyonghaiguai_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG015_wuyonghaiguai", Build);

        private static void Build(PlayerCardData data)
        {
            var confusion = KeywordEffects.Confusion();
            confusion.EffectId = "XG015_1_Confusion";
            data.EffectDataList.Add(confusion);
            var noEquipment = KeywordEffects.CannotBeAttached();
            noEquipment.EffectId = "XG015_2_NoEquipment";
            data.EffectDataList.Add(noEquipment);
            data.ExtraCost = new ExtraCostSpec { Kind = ExtraCostKind.DynamicDiscount, DiscountExpr = "乘算:2:计数:已毁灭地区" };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG015_4_DestroyAreaOnReveal", Timing = EffectTiming.UncoverTrigger,
                CardText = "现身触发：毁灭本地区。",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DestroyArea, Args = new Array<string> { "本地区" } },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG015_5_DoubleIconsInWater",
                Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.AreaHasSubCategory, Param = "水域" },
                FinalIconMultiplier = 2,
                CardText = "持续：若位于水域地区，则雾涌海怪上的能力图标数量增加一倍。",
            });
        }
    }
}
