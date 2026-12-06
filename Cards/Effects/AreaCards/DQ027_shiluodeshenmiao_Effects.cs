using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ027 失落的神庙 —— 地区卡"赢取触发"效果（赢取流程第5步，赢取者可选是否发动）。
    ///
    /// 卡文（赢取触发）：每位玩家自他的牌库中寻找一张牌，将该牌置于他的手中，然后洗牌。
    ///
    /// 实现：`Search{"", "手牌", "", "牌库", "每位玩家"}`。
    /// 与 DQ001（同为"每位玩家找一张"）的区别只在去向：这里是**手牌**（洗牌在落位之后，走通用收尾），
    /// DQ001 是**牌库顶**（洗牌必须在落位之前）。
    /// 检索**不是抓牌**：不广播 `OnDraw`、不因牌库空判负（见 `ApplySearchDestination` 的 `手牌` 分支）。
    /// </summary>
    public static class DQ027_shiluodeshenmiao_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ027_shiluodeshenmiao", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ027_A_WinTriggerSearchToHand",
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
                        Args = new Array<string> { "", "手牌", "", "牌库", "每位玩家" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取失落的神庙：每位玩家各自从自己的牌库寻找一张牌置于其手中，然后洗牌（检索不是抓牌）。",
            });
        }
    }
}
