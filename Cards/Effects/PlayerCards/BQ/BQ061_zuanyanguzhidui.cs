using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ061 钻研故纸堆（事务，策略，国家机构，费用 1，灰，隐秘：+6）。
    /// 卡文：
    ///   隐秘：+6（由 .tres SecretValue = 6 表达，非效果条目）
    ///   行动：将你墓地中的目标计划、任务或命令牌置于你的手中。
    /// </summary>
    public static class BQ061_zuanyanguzhidui_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ061_zuanyanguzhidui", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 行动：将你墓地中的目标计划、任务或命令牌置于你的手中。
            // 维度实查：「计划」「命令」为 SubCategories，「任务」为 CategoryFlag.Quest（QuestLand=24）；
            // DeckSearchFilter ';' 为 AND，故用 SpecAlt 表达「子类别:计划,命令 OR 类别:任务」。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ061_1_ReturnPlanQuestOrOrderFromGraveyard",
                CardText = "行动：将你墓地中的目标计划、任务或命令牌置于你的手中。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Forced = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    StructuredFilter = true,
                    Filter = "子类别:计划,命令",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    SpecAlt = new TargetSpec
                    {
                        Kind = TargetKind.Graveyard,
                        NeedsSelection = true,
                        StructuredFilter = true,
                        Filter = "类别:任务",
                        Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Bounce },
                },
                Duration = "瞬时",
                FaqNote = "仅限本方墓地；候选为「子类别含计划或命令」或「类别含任务（Quest）」的牌并集，结算时移回拥有者手牌。",
            });
        }
    }
}
