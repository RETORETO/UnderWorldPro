using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC008 破除 效果（事务卡，费用 3，`Defense = -1`）。
    /// 卡文：**额外费用：横置任意数量的本方僧侣，你每横置一个僧侣，破除所需的费用就减少1。
    ///       快速行动：消灭目标非人类且非天使角色。**
    ///
    /// 本批实现第 2 条（**零新原语**）：
    ///  · 「快速行动」＝ `OnSorceryCast` ＋ `PlayTiming.Response`（有优先权即可打出，含响应窗口）。
    ///  · 「消灭目标…角色」＝ `TargetRules` 取角色 ＋ 效果 `Destroy`。
    ///  · 「**非人类且非天使**」＝显式结构化 `Filter = "!子类别:人类;!子类别:天使"`：
    ///    `;` 段间 AND、段首 `!` 取反（`DeckSearchFilter` 语法，已被单目标校验消费）。
    ///    ⚠ **不能**用两条 `TargetRestriction.NotCurrentSubCategory`：该限制共用同一个 `Param`
    ///    （`param.Split('|')[0]`），两个排除无法同时表达。
    ///
    /// 实现 1/2 两条：
    ///  · **第 1 条**「额外费用：横置任意数量的本方僧侣，每横置一个减 1」＝ `ExtraCostKind.TapAnySubCategory`
    ///    ＋ `TapSubCategory="僧侣"`（**本批新增**）。用户 2026-11-07 拍板交互＝**弹窗多选**：
    ///    复用既有 `SelectHandCards` 多选窗，候选改取 `GetExtraCostTapCandidates`（本方/场上/角色/
    ///    未横置/具子类别），选中 N 个 ⇒ `extraDiscount=N` 且这 N 张**真的被横置**（不是"展示"）。
    ///    一个都不选 ⇒ 全额支付照样能打出。
    ///  · **第 2 条**「快速行动：消灭目标非人类且非天使角色」（见下，零新原语）。
    ///
    /// ⚠ 与 JC081「展示手牌减费」的区别别写混：展示**不改规则状态**，横置**改状态**；
    ///    两者共用 `extraRevealUids` 入参与多选窗，靠 `ExtraCost.Kind` 在支付阶段分流。
    /// </summary>
    public static class LC008_pochu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC008_pochu", Build);

        private static void Build(PlayerCardData data)
        {
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.TapAnySubCategory,
                TapSubCategory = "僧侣",
                TapIncludesAttachments = true,
                Mandatory = false,        // 「任意数量」含 0 个
            };

            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC008_2_DestroyNonHumanNonAngel",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,      // 卡文"快速行动"
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = true,             // 判据㉕：未写"其他/敌方"
                    // 「非人类**且**非天使」：段间 AND ＋ 段首 `!` 取反。
                    // 走 `Filter` 而不是两条 `Restrictions`：`NotCurrentSubCategory` 共用 `Param`，无法表达两个排除。
                    StructuredFilter = true,
                    Filter = "!子类别:人类;!子类别:天使",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy },
                },
                Duration = "瞬时",
                CardText = "快速行动：消灭目标非人类且非天使角色。",
                FaqNote = "人类角色与天使角色都不是合法目标；两类都不含的角色（如纯「奴仆」「吸血鬼」）才是。",
            });
        }
    }
}
