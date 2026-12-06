using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ011 拉斯维加斯 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：每位玩家各展示其牌库顶牌，若所展示牌的**印刷费用为偶数**，则他**可以**将该牌置于
    /// 其资产区作为一个资产，否则需将该牌洗回牌库。（0 为偶数）
    /// FAQ：展示顶牌为**没有费用**的牌（如熵力化身、白骨仆人）时，视为偶数。
    ///
    /// 实现：`EachPlayerRevealTop{"偶数","资产区","洗回牌库"}`
    ///  · 每位玩家（先手优先）展示自己牌库顶 → 判定**印刷费用**是否偶数（`Cost &lt; 0` 按偶数处理，符合 FAQ）；
    ///  · 满足 ⇒ 问"是否置于资产区"（用户口径：卡文"**可以**"），置入 `ZoneManager.MoveToAsset` ⇒ 按区域即视为资产；
    ///  · 不满足 / 拒绝 ⇒ `ReturnCardToDeck` + **洗牌**（卡文"洗回牌库"，不是"置入牌库底"）；
    ///  · 逐位处理完即推快照，后一位能看到前一位的结果。
    /// </summary>
    public static class DQ011_lasiweijiasi_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ011_lasiweijiasi", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ011_A_WinTriggerRevealTopEvenToAsset",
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
                        Verb = ActionVerb.EachPlayerRevealTop,
                        // 条件=偶数；满足→资产区；不满足→洗回牌库
                        Args = new Array<string> { "偶数", "资产区", "洗回牌库" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取拉斯维加斯：每位玩家展示牌库顶，印刷费用为偶数（无费用视为偶数）则可以置于其资产区，否则洗回牌库。",
            });
        }
    }
}
