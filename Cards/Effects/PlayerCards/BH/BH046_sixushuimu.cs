using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH046 思绪水母（角色，水母/意识，梦境行者，费用 1，紫忠诚 1，星领域，先手势力 1，防御 1）。
    /// 卡文：
    ///   灵体
    ///   现身触发：将你的牌库顶牌封印在思绪水母上。
    ///   神秘学博弈2。（手牌行动2，从你手中弃掉此牌：进行一次隐秘对抗。）
    /// </summary>
    public static class BH046_sixushuimu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH046_sixushuimu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH046_1_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "思绪水母具有常驻关键词「灵体」。",
            });

            // ② 现身触发：将你的牌库顶牌封印在思绪水母上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH046_2_UncoverSealDeckTopOnSelf",
                CardText = "现身触发：将你的牌库顶牌封印在思绪水母上。",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                RequireSourceVersionUnchanged = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "牌库顶", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "现身触发后将本方牌库顶一张牌移出牌库并封印在思绪水母上；牌库为空或思绪水母结算前离场/翻面时无事发生。",
            });

            // ③ 神秘学博弈2
            data.EffectDataList.Add(KeywordEffects.MysticGambit(
                cost: 2,
                effectId: "BH046_3_MysticGambit2"));
        }
    }
}
