using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ045 破颅而出 效果（事务卡，子类别 阴谋/梦境，费用 1）。
    /// 卡文：**快速行动：选择目标角色，若有其他卡牌被封印在其上，则消灭该角色。**
    ///
    /// 实现：
    ///  · `Timing = OnSorceryCast`（事务卡打出即结算）；
    ///  · `PlayTiming = Response`（卡文"快速行动"）；**不设** `LimitToActionPhaseOnly`（与"快速"矛盾）。
    ///  · 目标＝**目标角色**，卡文没写"本地区/本方/另一个" ⇒ 不筛地区与阵营
    ///    （用户口径 2026-10-29：没写的限制不加），故 `AllAreas = true` 打开全场候选。
    ///  · **"若有其他卡牌被封印在其上"是目标合法性，不是附加条件**：卡文把它写在"选择目标"之后、
    ///    "消灭"之前，读法唯一 —— 不合法的目标根本选不出来（`TargetRestriction.HasSealedCards`）。
    ///    ⚠ 不要写成 `Condition` 谓词：谓词在**结算时**还会再判一次，而封印牌在宿主死亡/离场时会被
    ///    detach，那时判会得到"目标已不合法"的假象（XQ005 踩过同款坑，见 MEMORY.md）。
    ///  · 消灭是**强制**的（卡文无"你可以"）⇒ `Forced` 保持缺省 true（事务卡本身也没有放弃窗口）。
    /// </summary>
    public static class XQ045_poluerchu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ045_poluerchu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ045_1_DestroyCharacterWithSeals",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,      // 快速行动
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    AllAreas = true,                   // 卡文未限定本地区
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.HasSealedCards,   // 「有其他卡牌被封印在其上」
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy }
                },
                Duration = "瞬时",
                FaqNote = "快速行动：消灭目标**身上有牌封印**的角色（不限地区、不限阵营）。",
            });
        }
    }
}
