using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH033 物种管控中心（附属 / 机构 / 国家机构 / 费用 2 / 绿忠诚 1）。
    ///
    /// 卡文：**结附于本方秘社
    ///        强制触发：当一个角色进场时，若该角色的印刷费用大于其操控者的资产数量，牺牲物种管控中心，然后消灭该角色。**
    ///
    /// 落地要点：
    ///  · ① 结附于本方秘社 ＝ `TargetRules{ TargetKind.Council, TargetRestriction.Friendly }`；
    ///  · ② 强制旁观进场触发：`EnterTriggerOther` ＋ `Scope = ZoneScope.AttachTarget` ＋ `Forced = true`；
    ///  · 事件卡筛 `"类别:角色;朝向:正面"`（排除暗藏者与附属），`Condition = EventCardCostExceedsControllerAssets`
    ///    （比较进场角色的印刷费用 `PlayerTemplate.Cost` 与其操控者资产区卡牌数量）；
    ///  · `TargetIsEventCard = true` ＋ `Target{ Kind = Character, NeedsSelection = false }`（不取目标，不受屏障拦截）；
    ///  · 动作 1：`Sacrifice{ "自身" }`（`RequireSourceVersionUnchanged = true`，若响应中本附属先离场则牺牲失败）；
    ///  · 动作 2：`Destroy{ "目标" }`（`ThenDependent = true`，「然后」从属段，牺牲失败则不消灭该角色）。
    /// </summary>
    public static class BH033_wuzhongguankongzhongxin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH033_wuzhongguankongzhongxin", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH033_2_ForcedDestroyOvercostedEntry",
                Timing = EffectTiming.EnterTriggerOther,
                Scope = ZoneScope.AttachTarget,
                Forced = true,
                EventCardFilter = "类别:角色;朝向:正面",
                Condition = new EffectCondition
                {
                    Predicate = "EventCardCostExceedsControllerAssets",
                },
                TargetIsEventCard = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = false,
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Sacrifice,
                        Args = new Array<string> { "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Destroy,
                        Args = new Array<string> { "目标" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                CardText = "强制触发：当一个角色进场时，若该角色的印刷费用大于其操控者的资产数量，牺牲物种管控中心，然后消灭该角色。",
                FaqNote = "双方正面角色进场时均监听；若印刷费用严格大于该角色操控者当前资产数，强制牺牲本附属然后消灭该角色（不取目标，可消灭带屏障角色）。",
            });
        }
    }
}
