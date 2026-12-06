using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ044 随风入梦 效果（事务卡，子类别 法术/心灵，费用 2，紫，领域【心灵】）。
    /// 卡文：**行动：从你的牌库中寻找一张梦境牌，将该牌封印在目标角色上，然后洗牌。**
    ///
    /// 实现：
    ///  · `Timing = OnSorceryCast`（事务卡打出即结算）。卡文写"行动"（不是"快速行动"）⇒ **不设** `PlayTiming`，
    ///    走事务卡缺省 A 档（限自己专属行动步骤 + 堆叠为空）。
    ///  · 目标＝角色（「目标角色」）。
    ///  · 动作＝`Search{"子类别:梦境","封印"}`：
    ///    `Args[0]` 筛选串 `子类别:梦境`（`DeckSearchFilter` 语法）；`Args[1]` 去向 `封印`
    ///    ⇒ `ApplySearchDestination` 的 `case "封印"` 用**本次结算的 `target`** 作为宿主
    ///    （`Args[2]` 留空＝不用"自身"作宿主）。
    ///  · **不加 `Shuffle` 动作**：检索自身收尾已 `ShuffleDeckOf(searcher)`（`destOwnsShuffle` 只对"牌库顶"为真），
    ///    卡文的"然后洗牌"是流程描述 ⇒ 再写一条会洗两次（结果相同但白跑一遍随机源）。
    /// </summary>
    public static class XQ044_suifengrumeng_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ044_suifengrumeng", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ044_1_SearchDreamSealOnTarget",
                Timing = EffectTiming.OnSorceryCast,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加, 范围]
                        Args = new Array<string> { "子类别:梦境", "封印" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "从你的牌库中找一张【梦境】牌，把它封印在目标角色上，然后洗牌（找不到则无事发生）。",
            });
        }
    }
}
