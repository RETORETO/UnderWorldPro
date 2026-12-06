using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ059 骇人畸变体 效果（角色 / 梦魇，费用 2，颜色 紫，战力 2）。
    /// 卡文：**死亡触发：对本地区的目标角色造成1点创伤。**
    ///
    /// 实现（零新原语）：
    ///  · `Timing = OnCardDied` ＋ **`EventCardMustBeSelf = true`**（"死亡触发"＝本卡自己死）；
    ///  · 目标＝本地区角色（`IsLocalZone`）；卡文只写"目标角色"，未排除敌我、也未写"另一个"
    ///    ⇒ `CanTargetSelf = true`（自身已进墓地，实际不会出现在候选里，但按判据㉕不擅自收紧）；
    ///  · 「造成1点**创伤**」＝`DealDamage{"1","创伤"}`（第二参数区分伤害/创伤，
    ///    与 `KeywordEffects.TraumaStrike` 同一口径）；创伤**不受**"防止伤害"类效果拦截。
    /// </summary>
    public static class JZ059_hairenjibianti_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ059_hairenjibianti", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ059_1_TraumaOnDeath",
                Timing = EffectTiming.OnCardDied,
                EventCardMustBeSelf = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    IsLocalZone = true,
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        Args = new Array<string> { "1", "创伤" },
                    },
                },
                Duration = "瞬时",
                CardText = "死亡触发：对本地区的目标角色造成1点创伤。",
                FaqNote = "造成的是**创伤**不是伤害（「防止伤害」拦不住）；本地区没有其他角色时无合法目标、不收集。",
            });
        }
    }
}
