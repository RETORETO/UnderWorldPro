using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH034 思维同步仪（附属 / 装备·机械 / 国家机构 / 费用 3 / 绿忠诚 1）。
    ///
    /// 卡文：**结附于目标敌方角色
    ///        进场触发：选择一项：
    ///         ·在所结附的角色上放置一个锁定标志，抓一张牌。
    ///         ·若所结附的角色上有锁定标志，你获得该角色的操控权直到思维同步仪离场。**
    ///
    /// 落地要点：
    ///  · ① 结附于目标敌方角色 ＝ `TargetRules{ TargetKind.Character, TargetRestriction.Enemy }`；
    ///  · ② 进场触发（`EnterTrigger` ＋ `Scope = ZoneScope.AttachTarget`），依 `ZoneManager.AttachAndRegister`
    ///    在 `EnterTrigger` 前建立宿主绑定与 `AttachHostLock`；
    ///  · 模式 1：`PlaceCounter{ "锁定标志", "1", "结附宿主" }` ＋ `Draw{ "1" }`；
    ///  · 模式 2：`GainControl{ "结附宿主", "直到来源离场" }`（带动作条件 `RequirePredicate = "宿主上有标志"`,
    ///    `RequireParam = "锁定标志,锁定标记"`）；夺控后宿主变为本方角色，思维同步仪不脱落（遵循 C-BH034），
    ///    且在思维同步仪离场时由 `_sourceBoundControl` 租约自动归还原操控者。
    /// </summary>
    public static class BH034_siweitongbuyi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH034_siweitongbuyi", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Enemy),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH034_2_EnterLockDrawOrStealHost",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "在所结附的角色上放置一个锁定标志，抓一张牌",
                        CardText = "在所结附的角色上放置一个锁定标志，抓一张牌。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.PlaceCounter,
                                Args = new Array<string> { "锁定标志", "1", "结附宿主" },
                            },
                            new EffectAction
                            {
                                Verb = ActionVerb.Draw,
                                Args = new Array<string> { "1" },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "若所结附的角色上有锁定标志，获得该角色操控权直到思维同步仪离场",
                        CardText = "若所结附的角色上有锁定标志，你获得该角色的操控权直到思维同步仪离场。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.GainControl,
                                Args = new Array<string> { "结附宿主", "直到来源离场" },
                                RequirePredicate = "宿主上有标志",
                                RequireParam = "锁定标志,锁定标记",
                            },
                        },
                    },
                },
                Duration = "瞬时",
                CardText = "进场触发：选择一项：·在所结附的角色上放置一个锁定标志，抓一张牌。"
                         + "·若所结附的角色上有锁定标志，你获得该角色的操控权直到思维同步仪离场。",
                FaqNote = "仅能结附于敌方角色；选择模式 2 夺控后宿主转为本方角色且本附属不脱落，本附属离场时归还宿主操控权。",
            });
        }
    }
}
