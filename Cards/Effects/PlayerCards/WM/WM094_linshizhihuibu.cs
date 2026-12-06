using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM094 临时指挥部（附属 / 设施·互联网 / 费用 1 / 副名「前线调度中心」）。
    ///
    /// 卡文：
    ///   结附于本方秘社
    ///   行动X，横置：在目标暗藏者上放置X个锁定标志。该能力不能被响应。 强制
    ///   触发：每当一个暗藏者现身时，除非其操控者为每个在其上的锁定标志支付1，否则终止之。
    ///
    /// 落地：
    ///  · 前缀「结附于本方秘社」＝`TargetRules{Council,Friendly}`；
    ///  · 「行动X，横置」＝`AttachmentActivated` ＋ `ActivateWindow="行动"` ＋ `ActivateCondition="横置本角色"`
    ///    ＋ `VariableManaCost`（玩家先选 X，`ValueExpr="代价数量"` 把所选值取成 `$X`，先例 JZ009）；
    ///  · 「该能力不能被响应」＝`CannotBeRespondedTo`（堆叠上不能被快速行动响应）；
    ///  · 「在目标暗藏者上放置X个锁定标志」＝`PlaceCounter{"锁定标志", "$X", "目标"}` ＋ `TargetKind.Covert`；
    ///  · 「除非…支付1，否则终止之」＝**替换式费用**（不是触发排序窗）：`RevealTaxCounter="锁定标志"`，
    ///    由 `TurnManager.RevealCovert` 经 `EffectEngine.RevealTaxFor` 把"身上锁定标志数"并进现身总费用；
    ///    付不起 ⇒ 拒绝现身（卡留在原处）。卡面的「强制」由此天然成立——玩家没有"不付也翻"的选项。
    /// </summary>
    public static class WM094_linshizhihuibu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM094_linshizhihuibu", Build);

        private static void Build(PlayerCardData data)
        {
            // 前缀：结附于本方秘社
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ① 行动X，横置：在目标暗藏者上放置 X 个锁定标志（不可被响应）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM094_1_LockCovertX",
                CardText = "行动X，横置：在目标暗藏者上放置X个锁定标志。该能力不能被响应。",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",     // 惯例写法：横置本卡自身（附属同样按 IsTapped 判定）
                VariableManaCost = true,              // 「行动**X**」：发动前由玩家选定 X
                ValueExpr = "代价数量",               // `$X` 在结算时替换成所选数字
                AllowZeroValue = true,                // X=0 合法（等于什么都不放，但费用也是 0）
                CannotBeRespondedTo = true,           // 「该能力不能被响应」
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,         // 「目标暗藏者」
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "锁定标志", "$X", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "X 由玩家在发动时选：付 X 点法力，在该暗藏者身上放 X 个锁定标志。"
                        + "锁定标志本身不阻止现身——它只是给下面的『现身税』计费。",
            });

            // ② 每当一个暗藏者现身时，除非其操控者为每个锁定标志支付 1，否则终止之（强制）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM094_2_RevealLockTax",
                CardText = "触发：每当一个暗藏者现身时，除非其操控者为每个在其上的锁定标志支付1，否则终止之。 强制",
                Timing = EffectTiming.Continuous,     // 替换式费用，不是触发排序窗（见 `RevealTaxCounter` 注释）
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "暗藏者现身时，其操控者须为身上每个锁定标志额外支付 1，否则现身被终止",
                RevealTaxCounter = "锁定标志",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                // 不设 `Forced`：本效果不是触发（不需要排序窗），卡面的「强制」由"费用必须付"本身兑现。
                FaqNote = "费用是**必须**付的（卡文『除非…否则终止』）：付得起就必须付，付不起就不能翻面。"
                        + "多个来源各自相加；本卡离场后立刻不再收费。",
            });
        }
    }
}
