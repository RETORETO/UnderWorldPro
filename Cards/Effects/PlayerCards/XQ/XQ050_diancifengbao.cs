using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ050 电磁风暴 效果（事务卡，策略/灾难，费用 3，棕）。
    /// 卡文：**额外费用：牺牲一个资产。 行动：消灭所有印刷费用小于或等于 X 的附属。X 为你所牺牲的资产的印刷费用。**
    ///
    /// 口径（用户 2026-11-03 裁定）：「事务卡上面写**行动**是正常写法，JC 中很多卡都是这样的；
    /// 门禁可以参考其他只写了行动两字的事务；**没有取值通道可以增加原语**」。
    /// 故本卡按**事务卡打出即结算**实现（`Timing = OnSorceryCast`），不是激活能力。
    ///
    /// ① **额外费用：牺牲一个资产**（本批新增原语 `ExtraCostKind.SacrificeAsset`）：
    ///  · 候选＝**本方资产区**的卡（`CardZone.AssetZone`）；**无候选 ⇒ 整张不能打出**（fail-closed）；
    ///  · 牺牲者由**打出者自己选择**（View 经 `NeedsExtraCostPlayerChoice` 弹选择窗；无 UI 走确定性兜底取首个）；
    ///  · 资产区不属"场上三区" ⇒ 牺牲按既有口径**只移入墓地、不广播死亡触发**
    ///    （与 `SacrificeChoice` 的「资产」分支完全一致，不另立新语义）。
    ///
    /// ② **X＝所牺牲资产的印刷费用**（复用既有的"跨动作取值"通道，本批把它真正接通）：
    ///  · `ValueExpr = "上一条动作卡:印刷费用"` + `ValueAtResolve = true`；
    ///  · 代价在**入堆叠之前**付清、结算时那张卡早已离场 ⇒ 由 `TurnManager` 记进
    ///    `StackEntry.ExtraCostCardUid`，结算前一刻 `EffectEngine.NoteCostProduct` 播种成"上一条动作产出的卡"
    ///    （`ClearActionOutcome` 一次性消费）。**X＝0 是合法值**（牺牲 0 费资产 ⇒ 只清掉 0 费附属），
    ///    `RefreshCrossActionValue` 对该路径不套"X=0 不算发动"的门禁 —— 见方法注释。
    ///
    /// ③ **消灭所有印刷费用 ≤ X 的附属**（本批新增动词 `DestroyAllWithCostAtMost`）：
    ///  · 集合＝**全部**附属（附属区 ∪ 争夺区上挂了结附关系的卡），**不限敌我、不限地区**（卡文"所有"）；
    ///  · 逐张走 `CardManager.DestroyInstance`（死亡统一出口 ⇒ 照常触发死亡时机）；
    ///  · 实际消灭数记入动作结果（`上一条动作数量`），便于将来"然后…"类卡文复用；
    ///  · 集合为空不算失败（卡文"消灭所有"允许一个都没有）。
    /// </summary>
    public static class XQ050_diancifengbao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ050_diancifengbao", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- 额外费用：牺牲一个资产（必须支付；无资产则不能打出） ----
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.SacrificeAsset,
                Mandatory = true,
                // 资产没有"子类别/地区/横置/暗藏者"这些角色专有语义 ⇒ **不设** `Sacrifice` 细则（留 null）。
                Sacrifice = null,
            };
            data.ExtraCostDescription = "牺牲一个资产";
            data.IsExtraCostMandatory = true;

            // ---- 行动：消灭所有印刷费用 ≤ X 的附属（X＝牺牲掉的资产的印刷费用） ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ050_1_DestroyAttachmentsCostAtMostX",
                Timing = EffectTiming.OnSorceryCast,        // 事务卡"打出即结算"
                Forced = true,                              // 事务卡上 Forced 无消费点（保留旧值，不参与模态判定）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                // 【跨动作取值】X 取自"代价产出的卡"（ sacrificed 资产）的**印刷费用**
                ValueExpr = "上一条动作卡:印刷费用",
                // 效果开头还拿不到"上一条动作"（代价尚未播种成动作）。`EvaluateDynamicValue` 对
                // `上一条动作*` 本就返回 NotApplicable（不设 X=0 门禁）；这里显式置位作双保险 + 自解释。
                ValueAtResolve = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DestroyAllWithCostAtMost,
                        // Args：[费用上限（$X）, 集合, 归属]；「所有」＝不限敌我 ⇒ 归属写「任意」
                        Args = new Array<string> { "$X", "附属", "任意" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "X＝**你为打出本卡而牺牲的那个资产**的印刷费用（不是费用、不是战力）。"
                        + "扫全场所有附属、不分敌我；附属上的结附关系随之一并解除。"
                        + "牺牲的是 0 费资产时 X=0，只清掉印刷费用为 0 的附属（效果仍然成立，不算未发动）。",
            });
        }
    }
}
