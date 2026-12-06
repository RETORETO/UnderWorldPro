using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ028 长滩 —— 地区卡"赢取触发"效果（赢取流程第5步，赢取者可选是否发动）。
    ///
    /// 卡文（赢取触发）：每位玩家自他的牌库中寻找一张**附属牌**，将该牌展示后置于其手中，然后洗牌。
    ///
    /// 实现：`Search{"类别:附属", "手牌", "展示", "牌库", "每位玩家"}`。
    /// 与 DQ021（墨尔本，事务牌）**同一条实现**，只有筛选串不同。
    /// 注：DQ010 香港卡文相同但写了"**可以**"（每位玩家可以各自寻找），属"逐玩家可选"，
    /// 本批次不做（`EffectAction.Optional` 是**来源控制者**级，不是逐玩家级）——见台账登记。
    /// </summary>
    public static class DQ028_zhangtan_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ028_zhangtan", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ028_A_WinTriggerSearchAttachment",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "类别:附属", "手牌", "展示", "牌库", "每位玩家" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取长滩：每位玩家各自从自己的牌库寻找一张附属牌，展示后置于其手中，然后洗牌。",
            });
        }
    }
}
