using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// 屏障；非抓牌步骤双方不能抓牌；入墓后可封印到水域；封印宿主地区略过调查。
    /// 用户 2026-11-12 裁定：入墓是触发，原「改为」错误，不能替代进入墓地。
    /// </summary>
    public static class JZ066_chenmiandehailatemiwosen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ066_chenmiandehailatemiwosen", Build);

        private static void Build(PlayerCardData data)
        {
            var barrier = KeywordEffects.Barrier();
            barrier.EffectId = "JZ066_1_Barrier";
            barrier.CardText = "屏障";
            data.EffectDataList.Add(barrier);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ066_2_BlockDrawOutsideDrawStep",
                CardText = "持续：所有玩家在非抓牌步骤不能抓牌。",
                Timing = EffectTiming.Static,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.BlockDrawOutsideDrawStep },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "仅在本卡正面处于争夺区时生效；双方牌库顶/底抓牌都受限，不影响不计抓牌的取牌。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ066_3_SealAfterEnteringGraveyard",
                CardText = "触发：当沉眠的海拉忒密沃森从任何区域进入墓地时，若你的资产区具有【紫】，你可以将其封印在目标水域地区。",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.Graveyard,
                EventCardMustBeSelf = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "资产区有", Param = "颜色:紫" },
                NeedsAreaTarget = true,
                AreaTargetSubCategory = "水域",
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true, AllAreas = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "自身", "目标地区" } },
                },
                RequireSourceVersionUnchanged = true,
                Duration = "瞬时",
                FaqNote = "用户 2026-11-12 裁定：先进入墓地，再产生可选触发并选择水域地区；进入墓地事件照常发生。"
                    + "本卡正常打出不受水域限制；结算前来源离开墓地则失效。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ066_4_SealingAreaSkipsInvestigation",
                CardText = "封印持续：封印着沉眠的海拉忒密沃森的地区略过调查对抗。",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.SealedZone,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.SkipSealingAreaCombat, Param = "调查" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只作用于直接封印本卡的地区；封印于该地区中的角色不算。离开封印区立即失效。",
            });
        }
    }
}
