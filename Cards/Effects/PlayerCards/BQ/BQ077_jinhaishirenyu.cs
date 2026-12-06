using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ077 近海食人鱼（角色，鱼，方碑序列，费用 1，黑）。
    /// 卡文：
    ///   不能被装备结附
    ///   持续：若位于水域地区，近海食人鱼获得［黑刀］。
    ///   墓地触发：当近海食人鱼从牌库进入本方墓地时，你可以将其放置进场并置于目标水域地区。
    /// </summary>
    public static class BQ077_jinhaishirenyu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ077_jinhaishirenyu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 不能被装备结附
            var cannotAttach = KeywordEffects.CannotBeAttached();
            cannotAttach.EffectId = "BQ077_1_CannotBeAttached";
            cannotAttach.CardText = "不能被装备结附";
            data.EffectDataList.Add(cannotAttach);

            // ② 持续：若位于水域地区，近海食人鱼获得［黑刀］（图标 + 战力双通道）。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ077_2_BlackBladeInWaterArea",
                CardText = "持续：若位于水域地区，近海食人鱼获得［黑刀］。",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "位于水域地区",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.AreaHasSubCategory,
                    Param = "水域",
                },
                ContinuousEffect = "若位于水域地区，近海食人鱼获得［黑刀］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "位于子类别含「水域」的地区时获得［黑刀］（图标与 +1 战力双通道），离开水域即失去。",
            });

            // ③ 墓地触发：当近海食人鱼从牌库进入本方墓地时，你可以将其放置进场并置于目标水域地区。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ077_3_EnterWaterAreaFromDeckToGraveyard",
                CardText = "墓地触发：当近海食人鱼从牌库进入本方墓地时，你可以将其放置进场并置于目标水域地区。",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.Graveyard,
                EventCardMustBeSelf = true,
                EnterGraveyardFromZones = "牌库",
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                NeedsAreaTarget = true,
                AreaTargetSubCategory = "水域",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Area,
                    NeedsSelection = true,
                    AllAreas = true,
                },
                RequireSourceVersionUnchanged = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        // [主体, 目的区, 朝向, 控制者参数(留空), 地区落点(留空=优先targetAreaId), 墓地身份锁]
                        Args = new Array<string> { "自身", "争夺区", "正面", "", "", "锁定墓地对象" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "从牌库进入本方墓地时可选触发，指定目标水域地区后将自身正面放置进场至该地区；"
                        + "入堆叠后若结算前离开墓地导致版本号变化，则不再从新区域拉回场上。",
            });
        }
    }
}
