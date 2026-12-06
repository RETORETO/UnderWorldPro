using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM007 天国之火（事务卡 / 法术·力场 / 费用 1 / 隐秘值 2）。
    ///
    /// 卡文：隐秘：+2，在本次隐秘对抗后，若你的资产区具有【黄】或【心心】，横置目标角色。
    ///       快速行动：对已横置的目标角色造成4点伤害。
    ///
    /// 落地十问要点：
    ///  · 「隐秘：+2」是**卡数据**（`.tres` 的 `SecretValue = 2`，已核对），不写在效果里。
    ///  · 「在本次隐秘对抗后」＝`OnSecretDuelEnded`（含平手；只在**本卡作为展示牌参与**时收集）。
    ///  · 条件「【黄】**或**【心心】」：`EvaluateCondition` 的 `A||B`（先切 `||`，`&` 结合更紧）。
    ///  · 「横置目标角色」＝`Tap`；目标**不限归属**（卡文没写"本方"）。
    ///  · 「快速行动」＝`OnSorceryCast` ＋ `PlayTiming = Response`（可在堆叠开放时作为响应打出）。
    ///  · 「已横置的目标角色」＝`RequireTapped = true`（候选与复检同一判据）。
    /// </summary>
    public static class WM007_tianguozhihuo_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM007_tianguozhihuo", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘段：在本次隐秘对抗后，若资产区有【黄】或【心心】，横置目标角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM007_2_TapAfterDuelIfYellowOrHeart",
                CardText = "在本次隐秘对抗后，若你的资产区具有【黄】或【心心】，横置目标角色。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Condition = new EffectCondition
                {
                    // 【黄】＝资产区黄色忠诚≥1；【心心】＝心灵领域忠诚≥2（资产区心心）——两者为「或」
                    Predicate = "AssetLoyaltyAtLeast|颜色:黄,1||心灵领域忠诚≥2（资产区心心）",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = true,     // 「目标角色」不限归属，也不排除来源
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Tap },
                },
                Duration = "瞬时",
                FaqNote = "只有本卡作为展示牌参与了本次隐秘对抗才会触发（平手也算「本次对抗后」）；"
                        + "资产区有黄色图标或有心灵领域忠诚 2 即可，两条件任一成立。",
            });

            // ② 快速行动：对已横置的目标角色造成4点伤害
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM007_3_QuickDamageTapped",
                CardText = "快速行动：对已横置的目标角色造成4点伤害。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,          // 卡文写「快速行动」＝可作响应打出
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Tapped },
                    NeedsSelection = true,
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        Args = new Array<string> { "4" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只能指定**已横置**的角色（未横置的连候选都不出现）；4 点伤害按通常伤害规则结算。",
            });
        }
    }
}
