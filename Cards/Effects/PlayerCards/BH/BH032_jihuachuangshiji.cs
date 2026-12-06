using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH032 计划：创世纪 效果（**附属**，费用 1 ＋ 忠诚 1；策略／计划）。
    /// 卡文：**结附于本方秘社　【隐秘】秘密计划　可推进
    ///        行动：牺牲计划：创世纪：自你牌库顶的X张牌中寻找一个印刷费用小于或等于X的角色牌，
    ///        将该角色放置进场并置于目标地区，将其余牌以随机顺序置于你的牌库底。X等于本附属上的推进标志数量。**
    ///
    /// 三段（卡文没有"非资产"，故不接 `NonAsset`）：
    ///  ① 结附于本方秘社 —— `TargetRules{Council, Friendly}`；
    ///  ② 【隐秘】秘密计划 —— `SecretPlan` ＋ `SecretPlanNeedsCovertMark`；
    ///  ③ 可推进 —— `CanAdvance`。
    ///  ④ 行动：牺牲计划 → 从**牌库顶 X 张**找费用 ≤ X 的角色牌 → 进场到**目标地区** → 其余牌随机置底。
    ///
    /// 写法要点（每条都对应一个既有原语）：
    ///  · 「牺牲创世纪」＝**发动代价** `ActivateCondition="牺牲本卡"`（入堆叠**之前**支付，用户 2026-11-20
    ///    裁定「附属允许在代价层 Sacrifice」）——不是动作链第一步：代价付不出就不会入堆叠，
    ///    与卡文「代价先付、不可被响应」一致。同通道先例：JZ011／JZ040／LC026。
    ///  · `X` ＝ `ValueExpr = "计数:卡上标志:推进标志:自身:死亡快照"`。**为什么带第 5 段**：
    ///    代价在入堆叠前就把本卡送进墓地，进墓地 `ResetToBaseState()` 会 `_counters.Clear()` ⇒
    ///    只读实时值得到 X=0（不报错、效果「看着发动了却什么都没找到」）。快照由 `ResolveDeath` 在
    ///    死亡广播前抓，正是"死亡那一刻的推进数"。推进数只在激活时变（`AdvancePlan`），故与实时值同数。
    ///  · 「牌库顶的 X 张」＝ `Args[3]="牌库顶:$X"`（`$X` 在执行前被替换成数字，`TryResolveTopDeckScope` 认）；
    ///  · 「费用**小于或等于** X」＝ 筛选段 `费用<=$X`（`DeckSearchFilter` 印刷费用区间）；
    ///  · 「其余牌以随机顺序置于你的牌库底」＝ `Args[2]="余牌置底"`（NP25 新增）：
    ///    取走选中那张后，把本次范围里剩下的牌打乱后逐张 `ReturnCardToDeck(toTop:false)`，
    ///    **不洗整库** —— 洗整库会打乱 X 张之外的顺序，与「预测」类效果冲突。
    ///  · 「置于**目标地区**」＝ `NeedsAreaTarget=true`（**不是** `Target.Kind=Area`：后者是"目标是地区卡"，
    ///    会走卡目标校验）。检索去向「进场」经 `ResolveSearchArea` 优先取本次结算的目标地区，
    ///    所以声明的地区就是落点（不是"来源所在地区"）。
    /// </summary>
    public static class BH032_jihuachuangshiji_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH032_jihuachuangshiji", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.SecretPlan = true;
            data.SecretPlanNeedsCovertMark = true;
            data.CanAdvance = true;

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH032_4_SacrificeTopDeckSearch",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                Forced = false,
                ActivateCondition = "牺牲本卡",   // 代价：入堆叠前牺牲本附属（不是动作）
                // X＝推进标志数：本卡在**入堆叠前**已被牺牲 ⇒ 进墓地 `_counters.Clear()` ⇒ 必须读死亡快照，
                // 否则 X 恒 0、检索范围变成『牌库顶 0 张』且**不报错**。
                ValueExpr = "计数:卡上标志:推进标志:自身:死亡快照",
                // 「置于**目标地区**」＝`NeedsAreaTarget`（激活能力的目标地区通道），不是 `Target.Kind=Area`：
                // 后者是"目标是一个地区卡"，会走卡目标校验并要求给出 `target` 实例；
                // `NeedsAreaTarget` 才是"本次结算带一个 targetAreaId"的正式声明（`GetLegalAreaTargets` 的判据）。
                NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选] [去向] [附加＝余牌置底] [范围＝牌库顶 X 张]
                        Args = new Array<string> { "费用<=$X;类别:角色", "进场", "余牌置底", "牌库顶:$X" },
                    },
                },
                Duration = "瞬时",
                CardText = "行动：牺牲计划：创世纪：自你牌库顶的X张牌中寻找一个印刷费用小于或等于X的角色牌，"
                         + "将该角色放置进场并置于目标地区，将其余牌以随机顺序置于你的牌库底。",
                FaqNote = "X＝本附属上的推进标志数量（代价先付 ⇒ 结算时读死亡快照，与牺牲前的实时值同数）。"
                        + "「其余牌」只指本次范围（牌库顶 X 张）里没被取走的那些，**不洗整库**。",
            });
        }
    }
}
