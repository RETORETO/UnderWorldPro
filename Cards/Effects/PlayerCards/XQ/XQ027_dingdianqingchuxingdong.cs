using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ027 定点清除行动 效果（事务卡，子类别 阴谋，费用 4，灰）。
    /// 卡文：**行动：消灭所有暗藏者。**
    /// FAQ：**定点清除行动会消灭敌我双方在所有地区的暗藏者。**
    ///
    /// 实现：
    ///  · `Timing = OnSorceryCast`（事务卡打出即结算）；卡文写"行动"（不是"快速行动"）⇒
    ///    **不设** `PlayTiming`，走事务卡缺省 A 档（限自己专属行动步骤 + 堆叠空）。
    ///  · 群体：`MassMode = AllInArea` + **`AllAreas = true`**。两者缺一不可——
    ///    `AllInArea` 只是"对集合而非单卡"，地区仍取"目标地区/来源地区"；
    ///    真正跨全部争夺区的是 `AllAreas`（秘社批次 MSJC013 加的同款开关，
    ///    `MassTargetPool.Collect` 里显式分支，不沿用"空 area 回落来源地区"）。
    ///  · 大类＝`TargetKind.Covert`（暗藏者）。**不要**写成 `Character + IncludeCovert`：
    ///    `IncludeCovert` 是"角色或暗藏者都算"（放宽），而卡文只要暗藏者（收窄），
    ///    用错会把正面角色一起清掉。
    ///  · **双方一视同仁**（FAQ 明写"敌我双方"）⇒ 不加 `Friendly`/`Enemy` 精筛。
    ///  · `NeedsSelection = false`（群体动作不选单目标）。
    ///  · `CanTargetSelf` 保持缺省 false：事务卡不在场上，`MassTargetPool` 的来源卡排除逻辑
    ///    对本卡无副作用（来源是事务牌本身，不在争夺区集合里）。
    /// </summary>
    public static class XQ027_dingdianqingchuxingdong_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ027_dingdianqingchuxingdong", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ027_1_DestroyAllCoverts",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,       // 只清暗藏者（不是"角色或暗藏者"）
                    NeedsSelection = false,
                    MassMode = MassMode.AllInArea,  // 群体，不选单目标
                    AllAreas = true,                // FAQ：**所有地区**，敌我双方
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy }
                },
                Duration = "瞬时",
                FaqNote = "行动：消灭所有地区、敌我双方的**所有暗藏者**（一次结算完成，正面角色不受影响）。",
            });
        }
    }
}
