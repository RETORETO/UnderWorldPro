using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH037 赛伊拉的运势风暴（事务 / 法术·命运 / 圣贤 / 费用 2 / 蓝忠诚 1 / 有条件隐秘 +3）。
    ///
    /// 卡文：**隐秘：若你的手牌数量等于或大于四张，+3
    ///        行动：弃掉你的手牌，然后抓等量的牌。若本方秘社上有【隐秘】，额外抓一张牌。**
    ///
    /// 落地要点：
    ///  · 「隐秘：若你的手牌数量等于或大于四张，+3」已落 `.tres` 的
    ///    `SecretValueCondition = "HandAtLeast=4"` ＋ `SecretValueConditional = 3`；
    ///  · 「行动」＝ `OnSorceryCast`（常规行动档，非快速）；
    ///  · 动作 1：`Discard{ "全部", "自己", "自选", "抓等量" }`（弃掉全部手牌并抓等量；0 手牌合法弃 0 抓 0）；
    ///  · 动作 2：`Draw{ "1" }` ＋ `RequirePredicate = "CouncilMarkAtLeast"` ＋ `RequireParam = "隐秘,1"`
    ///    （独立第二句，不标 `ThenDependent`，0 手牌时本方秘社有【隐秘】仍照常抓 1 张，遵循 C-BH037 / R06）。
    /// </summary>
    public static class BH037_saiyiladeyunshifengbao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH037_saiyiladeyunshifengbao", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH037_1_DiscardHandDrawEqualBonus",
                Timing = EffectTiming.OnSorceryCast,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "全部", "自己", "自选", "抓等量" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        RequirePredicate = "CouncilMarkAtLeast",
                        RequireParam = "隐秘,1",
                    },
                },
                Duration = "瞬时",
                CardText = "行动：弃掉你的手牌，然后抓等量的牌。若本方秘社上有【隐秘】，额外抓一张牌。",
                FaqNote = "弃掉所有剩余手牌并抓等量牌（0 手牌时弃 0 抓 0）；随后若本方秘社上有【隐秘】标志，独立额外抓 1 张牌。",
            });
        }
    }
}
