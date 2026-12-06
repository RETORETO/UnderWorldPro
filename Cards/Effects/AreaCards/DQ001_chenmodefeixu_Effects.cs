using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ001 沉没的废墟 —— 地区卡"赢取触发"效果（赢取流程第5步，赢取者可选是否发动）。
    ///
    /// 卡文（赢取触发）：每位玩家从他的牌库中寻找一张牌，将他的牌库洗牌，然后**将该牌置于其牌库顶**。
    ///
    /// 实现：`Search{"", "牌库顶", "", "牌库", "每位玩家"}`。
    ///  · `Args[4]="每位玩家"` ⇒ 双方**各自检索自己的牌库**、自己挑、洗自己的牌库（先手优先，逐位串行）；
    ///  · `Args[1]="牌库顶"` ⇒ 该去向**自己先洗牌再放顶**（卡文顺序"洗牌，然后置于牌库顶"），
    ///    否则刚放上去的牌会被收尾的洗牌洗走；
    ///  · 筛选为空＝"寻找**一张牌**"（任意牌），与 JC131 同口径。
    /// </summary>
    public static class DQ001_chenmodefeixu_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ001_chenmodefeixu", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ001_A_WinTriggerSearchToDeckTop",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,          // 不需要玩家选目标（检索在动作内部逐人处理）
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "", "牌库顶", "", "牌库", "每位玩家" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取沉没的废墟：每位玩家各自从自己的牌库寻找一张牌，将该牌库洗牌，然后把该牌置于其牌库顶。",
            });
        }
    }
}
