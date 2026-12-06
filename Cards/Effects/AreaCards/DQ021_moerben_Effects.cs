using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ021 墨尔本 —— 地区卡"赢取触发"效果（赢取流程第5步，赢取者可选是否发动）。
    ///
    /// 卡文（赢取触发）：每位玩家自他的牌库中寻找一张**事务牌**，将该牌展示后置于其手中，然后洗牌。
    ///
    /// 实现：`Search{"类别:事务", "手牌", "展示", "牌库", "每位玩家"}`。
    ///  · `Args[0]="类别:事务"` ⇒ 只筛事务卡（`DeckSearchFilter`，未命中就不算候选，找不到也照常洗牌）；
    ///  · `Args[2]="展示"` ⇒ 取到后**公开展示**（`HasArg(action,"展示")` → `RevealCardPublicly`）。
    /// </summary>
    public static class DQ021_moerben_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ021_moerben", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ021_A_WinTriggerSearchSorcery",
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
                        Args = new Array<string> { "类别:事务", "手牌", "展示", "牌库", "每位玩家" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取墨尔本：每位玩家各自从自己的牌库寻找一张事务牌，展示后置于其手中，然后洗牌。",
            });
        }
    }
}
