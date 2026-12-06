using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM019 火力压制（附属 / 战术）。
    ///
    /// 卡文：
    ///   结附于本方秘社
    ///   准备步骤触发：若本方角色的［黑刀］与［白刀］图标数量之和**大于**敌方，抓一张牌；
    ///                 若**小于或等于**敌方，则你**可以**支付2然后在**目标本方角色**上放置一个［黑刀］能力图标标志。
    ///
    /// 两个互斥的准备触发在收集时确定分支。支付分支与 JC061 共用选目标、确认费用、入堆叠的顺序。
    /// </summary>
    public static class WM019_huoliyazhi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM019_huoliyazhi", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Council,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM019_1_PrepareIconCompare",
                CardText = "准备步骤触发：若本方角色的［黑刀］与［白刀］图标数量之和大于敌方，抓一张牌。",
                Timing = EffectTiming.OnTurnStarted,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Condition = new EffectCondition
                {
                    Predicate = "本方图标多于敌方",
                    Param = "黑刀,白刀",
                    PredicateAtTriggerOnly = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM019_2_PreparePayForIcon",
                CardText = "准备步骤触发：若本方角色的［黑刀］与［白刀］图标数量之和小于或等于敌方，则你可以支付2然后在目标本方角色上放置一个［黑刀］能力图标标志。",
                Timing = EffectTiming.OnTurnStarted,
                Condition = new EffectCondition
                {
                    Predicate = "本方图标不多于敌方",
                    Param = "黑刀,白刀",
                    PredicateAtTriggerOnly = true,
                },
                OptionalPayCost = 2,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "黑刀", "1", "目标" } },
                },
                Duration = "瞬时",
                FaqNote = "触发时比较图标。小于或等于敌方时先选本方目标角色，再决定是否支付 2。确认支付后才入堆叠。",
            });
        }
    }
}
