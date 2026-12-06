using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM009 尘归尘（事务卡）。
    ///
    /// 卡文：
    ///   隐秘：在本次隐秘对抗后，若你的资产区具有【黄】，你可以支付2，然后消灭目标附属。
    ///   非资产
    ///   行动：消灭所有附属。
    ///
    /// 本文件承载全部三条：
    ///  · WM009-1（隐秘后续句）挂在"隐秘对抗后"（`OnSecretDuelEnded`）＋"资产区具有【黄】"
    ///    （`AssetLoyaltyAtLeast{Param="颜色:黄,1"}`）＋「你可以支付2」⇒ `OptionalPayCost=2`
    ///    （入堆叠前问一次是/否，不付 ⇒ 该触发不入堆叠、不扣费）。
    ///  · WM009-2（非资产）与 WM009-3（消灭所有附属）见下方。
    ///
    /// 落地十问要点：
    ///  · 第 7 问（目标）：「**所有**附属」＝群体口径 ⇒ `MassMode = AllInArea` ＋ `AllAreas = true`
    ///    （不是"本地区"，是全场）＋ `Kind = TargetKind.Attachment`；`NeedsSelection = false`（不选单目标）。
    ///  · 第 8 问（动作）：`Destroy` ＋ `MassInArea = true`（对集合里每张卡各执行一次）。
    ///    与 DQ004「所有角色翻面」同构，区别只在 `TargetKind`。
    ///  · 「行动」＝行动能力，进堆叠、可被响应（不设 `PlayTiming`）。
    /// </summary>
    public static class WM009_chenguichen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM009_chenguichen", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘：在本次隐秘对抗后，若你的资产区具有【黄】，你可以支付2，然后消灭目标附属
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM009_1_DestroyAttachmentAfterDuel",
                CardText = "在本次隐秘对抗后，若你的资产区具有【黄】，你可以支付2，然后消灭目标附属。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Condition = new EffectCondition
                {
                    // 「资产区具有【黄】」＝资产区黄色忠诚 ≥ 1
                    Predicate = "AssetLoyaltyAtLeast",
                    Param = "颜色:黄,1",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Attachment,   // 卡文「目标附属」不限敌我
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy },
                },
                // 「**你可以**支付2」⇒ 入堆叠前问"是/否支付 2"：不付 ⇒ 整条触发不入堆叠（也不扣费）
                OptionalPayCost = 2,
                Duration = "瞬时",
                FaqNote = "只有本卡作为展示牌参与了本次隐秘对抗才触发；资产区没有【黄】或选择不支付 2 时无事发生"
                        + "（不支付＝该触发不入堆叠，费用一点不扣）。",
            });

            // ② 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM009_2_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 行动：消灭所有附属
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM009_3_DestroyAllAttachments",
                Timing = EffectTiming.OnSorceryCast,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Attachment,
                    MassMode = MassMode.AllInArea,
                    AllAreas = true,           // 「所有」＝全场，不限本地区
                    MassSequential = true,     // 逐张消灭（死亡触发按顺序进入堆叠）
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy, MassInArea = true },
                },
                Duration = "瞬时",
                CardText = "行动：消灭所有附属。",
                FaqNote = "全场（含双方、含结附在秘社上的）所有附属一起被消灭；角色不受影响。",
            });
        }
    }
}
