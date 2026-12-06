using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ019 达摩克里斯之剑 效果（**附属**，费用 4 ＋ 灰忠诚 1；副名 天基动能武器系统；设施/机构/机械；国家机构）。
    /// 卡文：**结附于本方秘社
    ///        进场触发：若本方秘社为哨兵，在达摩克里斯之剑上放置一个充能标志。
    ///        行动，横置：在达摩克里斯之剑上放置一个充能标志。
    ///        行动，横置，从达摩克里斯之剑上移除X个充能标志：对目标角色造成X点伤害。**
    ///
    /// 四段：
    ///  ① 「结附于本方秘社」＝`TargetRules = [TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly)]`
    ///     （先例 JC009/JC082/XQ030）。
    ///  ② 进场触发：条件「本方秘社为**哨兵**」走 `Predicate="秘社是"`＋`Param="哨兵"`
    ///     （比对 `CouncilTemplate.CardName`；⚠ 不要用"秘社组织"/"秘社为"——那比对组织名，会永远不成立）。
    ///     卡文无「强制触发」⇒ 可选（8.3.3）。
    ///  ③ 行动横置：在自己身上放一个充能标志。
    ///  ④ 行动横置 + **移除 X 个充能标志作为发动代价**：对目标角色造成 X 点伤害。
    ///     · X ＝ **已支付的代价数量**（`ValueExpr="代价数量"` → `StackEntry.EventAmount`，先例 JC055），
    ///       ⚠ **不能**用 `计数:卡上标志:充能标志`：那是"付完再读"，会按剩余数量结算；
    ///     · `CounterCostSpec{AmountByPlayerChoice}` 的 X ≥ 1（不允许 0），上限＝本卡当前标志数，
    ///       候选只限本卡（`SelfOnly=true`，卡文点名"从达摩克里斯之剑上移除"）。
    /// </summary>
    public static class CQ019_damokelisizhijian_Effects
    {
        /// <summary>充能标志名（卡文「充能标志」；标志名是任意字符串，无需登记）。</summary>
        public const string ChargeMarker = "充能标志";

        public static void Register()
            => CardEffectFactory.Register("CQ019_damokelisizhijian", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 结附于本方秘社
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ② 进场触发：本方秘社为哨兵 → 放一个充能标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ019_2_ChargeIfCouncilSentinel",
                CardText = "进场触发：若本方秘社为哨兵，在达摩克里斯之剑上放置一个充能标志。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "秘社是", Param = "哨兵" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { ChargeMarker, "1", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "「秘社为哨兵」比对秘社**卡名**（MSJC014 哨兵）；进场那一刻判一次，之后秘社变化不重跑。",
            });

            // ③ 行动，横置：放一个充能标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ019_3_TapAddCharge",
                CardText = "行动，横置：在达摩克里斯之剑上放置一个充能标志。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { ChargeMarker, "1", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "横置本附属作为代价，在自己身上放一个充能标志（无目标、无费用）。",
            });

            // ④ 行动，横置，移除 X 个充能标志：对目标角色造成 X 点伤害
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ019_4_RemoveChargesDealX",
                CardText = "行动，横置，从达摩克里斯之剑上移除X个充能标志：对目标角色造成X点伤害。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Forced = false,
                ValueExpr = "代价数量",           // X ＝ 本次已移除的标志数（费用快照）
                CounterCost = new CounterCostSpec
                {
                    Markers = new Array<string> { ChargeMarker },
                    AmountByPlayerChoice = true,  // X 由发动者选（≥1，上限＝本卡当前标志数）
                    SelfOnly = true,              // 只从本卡上移除
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        Args = new Array<string> { "$X" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "X＝已移除的标志数（先付后结算，不是剩余数）；卡上没有充能标志时该能力不可发动；" +
                          "目标角色不限地区、不限阵营。",
            });
        }
    }
}
