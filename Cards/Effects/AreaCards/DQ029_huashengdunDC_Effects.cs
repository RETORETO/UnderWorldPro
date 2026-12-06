using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ029 华盛顿 D．C． —— 地区卡"赢取触发"（批次3·2026-11-02）。
    ///
    /// 卡文：赢取触发：由赢取华盛顿 D．C．的玩家开始，每位玩家**可以**各将一个角色或附属牌从其手中
    /// **放置进场**，并置于目标地区或结附于合法目标上。（不需要支付费用或满足忠诚需求。）
    ///
    /// 实现＝`ActionVerb.EachPlayerFreePlaceFromHand`（用户 2026-11-02 口径，2026-11-04 收紧为**取目标效果**）：
    ///  · 选项在**入堆叠之前**锁定（`TurnManager.CollectFreePlaceChoicesAsync`）：按**玩家优先权顺序**逐位询问
    ///    （本卡来源＝地区卡 ⇒ "由赢取者开始"，与结算期 `ResolvePlayerSide("每位玩家")` 同一真相源）：
    ///    先问"是否放置"（选否＝该玩家不选目标），选是 → 选一张手牌 → 按该手牌的合法目标选目标
    ///    （角色 → 选地区；附属 → 选卡或地区）；
    ///  · 结算**不再询问**，只按锁定结果落地（`StackEntry.FreePlaceChoices`）；目标丢失沿用 **D16 判据**：
    ///    手牌的目标卡 `VersionId` 变了 / 放置目标地区编号已不存在（被赢取换新地区）/ 结附宿主编号变了
    ///    ⇒ **该条**不结算，其余玩家照常（不另造一套丢失机制）；
    ///  · **不是免费打出**：不经过 `PlayCard`（不付费、不查忠诚、不占行动权），结算时直接置入；
    ///  · 结附**地区**时宿主传 null（地区实例本身也是 `CardInstance`，绝不能用"能取到实例"判成卡）。
    /// </summary>
    public static class DQ029_huashengdunDC_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ029_huashengdunDC", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ029_A_WinTriggerFreePlaceFromHand",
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
                    new EffectAction { Verb = ActionVerb.EachPlayerFreePlaceFromHand },
                },
                Duration = "瞬时",
                FaqNote = "赢取华盛顿 D．C．：由赢取者开始，每位玩家可以各从手中把一个角色（置于目标地区）"
                        + "或附属（结附于合法目标）免费放置进场；不付费、不检查忠诚。",
            });
        }
    }
}
