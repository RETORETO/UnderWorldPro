using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ004 奇兽设计师（角色，人类/法师，帷幕守望，费用 2，黄，心领域，隐秘：+5）。
    /// 卡文：
    ///   隐秘：+5（由 .tres SecretValue = 5 表达，非效果条目）
    ///   触发：当一个本方梦境进场时，你可以从手中选择一张【星】领域的牌，将其封印在本方秘社上，然后抓一张牌。
    /// </summary>
    public static class BQ004_qishoushejishi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ004_qishoushejishi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 触发：当一个本方梦境进场时，从手牌选一张【星】领域牌封印在本方秘社上，然后抓一张牌。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ004_1_SealStarAndDrawOnDreamEnter",
                CardText = "触发：当一个本方梦境进场时，你可以从手中选择一张【星】领域的牌，将其封印在本方秘社上，然后抓一张牌。",
                Timing = EffectTiming.EnterTriggerOther,
                Forced = false,
                EventCardRelation = "本方",
                EventCardFilter = "子类别:梦境",
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        // [来源, 宿主, 附加, 手牌筛选]：仅允许选择【星】领域手牌封印在本方秘社上
                        Args = new Array<string> { "手牌", "本方秘社", "", "领域:星空" },
                    },
                    // 「然后抓一张牌」＝从属段：若手中无【星】领域牌或未完成封印，则跳过抓牌
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "旁观进场触发（EnterTriggerOther），监听所有本方「梦境」子类别卡牌进场；"
                        + "「然后抓一张牌」为从属段，手牌无【星】领域牌导致未完成封印时不抓牌。",
            });
        }
    }
}
