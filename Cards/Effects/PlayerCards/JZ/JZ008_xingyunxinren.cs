using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ008 幸运新人 效果（角色 / 人类·猎手，费用 1，颜色 绿，防御 2）。
    /// 卡文：**屏障（该角色不能成为敌方卡牌或能力的目标。）**
    ///
    /// 实现：纯关键词接线 ⇒ `KeywordEffects.Barrier()`（与 JC 侧同款，零新原语）。
    /// 「屏障」的规则语义由 `CardManager.IsBarrierBlocking` 在**目标校验**处统一消费，
    /// 卡侧只需把关键词挂上，不要另写"不能成为目标"的判定（否则两处判定必然分叉）。
    /// </summary>
    public static class JZ008_xingyunxinren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ008_xingyunxinren", Build);

        private static void Build(PlayerCardData data)
        {
            var barrier = KeywordEffects.Barrier();
            barrier.EffectId = "JZ008_1_Barrier";
            barrier.CardText = "屏障（该角色不能成为敌方卡牌或能力的目标。）";
            data.EffectDataList.Add(barrier);
        }
    }
}
