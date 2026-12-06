using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ012 深渊惧影盖罗涅 效果（角色，费用 5 ＋ 红忠诚 2；梦魇/灾难；鸣钟教派；调查 1 / 战力 1 / 力量 1 / 先攻调查 1 / 防 3）。
    /// 卡文：
    ///   **行动，先兆（从手中展示此牌），2：若你的资产区具有【红红】，在目标地区生成一个邪教徒角色指示物。
    ///     该能力只能在准备步骤发动且每回合只能发动一次。
    ///     额外费用：牺牲X个角色。打出或付费现身深渊惧影盖罗涅的所需费用减少X。**
    ///
    /// 实现 2/2：
    ///
    /// ① 「行动，先兆…，2：…该能力只能在准备步骤发动且每回合只能发动一次」
    ///    ＝**手牌行动**通道（K27，先例 LC014 米达伦），逐项对照：
    ///      · `Scope = HandZone` ＋ `Timing = CharacterActivated`：牌在**手牌里**被发动；
    ///      · `OmenReveal = true`（先兆）：发动被接受时公开展示本卡，**不改规则状态、不离开手牌**；
    ///      · `Cost = 2`（「，2：」）＋ `MaxUsesPerTurn = 1`（每回合一次）；
    ///      · `OnlyPhases = PhaseGateRule.PreparePhaseName`（只能在准备步骤发动）；
    ///      · ⚠ `ActivateWindow` 必须写「准备」而**不能**写「行动」——`CanEnterBasicActionMask` 会把
    ///        「行动」要求成"自己的行动步骤"，而准备步骤不是任何人的行动步骤 ⇒ 写成「行动」这条能力永远发动不了。
    ///
    /// ② 「若你的资产区具有【红红】，在目标地区生成一个邪教徒角色指示物」
    ///      · 【红红】＝**资产区颜色忠诚 ≥ 2 点红**，走既有谓词 `AssetLoyaltyAtLeast`（`Param="颜色:红,2"`），
    ///        数据源是 `PlayerManager.GetColorLoyalty`——它按资产区每张卡的 `Colors` 数组逐色 +1，
    ///        与本卡自身的红色忠诚需求（`ColorLoyaltyRequirements = {红, 2}`）**同一口径**，
    ///        不是领域忠诚（【红】不是魔法领域，`DomainLoyaltyAtLeast` 只认心/神圣/星空/死亡/鲜血五个域）。
    ///        ⚠ 不要把它写成 `DeckSearchFilter` 的 `颜色:红`：那是"**含**红即可"，判不出"含两次"。
    ///      · 写成效果级 `Condition`（＝前置门禁，见 `ActivateEligibility.ConditionAllowsActivation`）：
    ///        不红红就**根本不能发动**这条能力，玩家连 2 费都付不出去。这与"发动了但什么都不做"不同，
    ///        卡文「2：**若**…」在规则上是这条能力的发动条件。
    ///      · 落点「目标地区」⇒ `NeedsAreaTarget = true`（候选＝全部已注册地区），
    ///        `GenerateToken` 的 `Args[2]="目标地区"` 由结算时的 `targetAreaId` 解析。
    ///      · 指示物模板 `TK008_xiejiaotu`（邪教徒，`CategoryFlag=33`＝指示物角色）与 CQ011 同一个常量。
    ///
    /// ③ 「额外费用：牺牲X个角色。打出或付费现身…所需费用减少X」
    ///      · `Kind = SacrificeMany` ＋ `SacrificeCount = 0`（＝**任选 X，可为 0**，不是"固定 0 个"）；
    ///      · `DiscountEqualsSacrificeCount = true`（**本批新增字段**）：减费量＝本次真正牺牲的张数。
    ///        为什么不复用 `DynamicDiscount`：后者的 `DiscountExpr` 在**牺牲发生之前**求值，
    ///        而这里的 X 只能来自"玩家这次选了牺牲几个人"这个选择结果，局面里并不存在一个"已经等于 X 的计数"；
    ///      · 「打出**或付费现身**」两条通道：`SacrificeMany` 分支本身不看 `IsCovert`，故两条通道同口径，
    ///        **不需要**设 `AppliesOnCovert`（那是 `DynamicDiscount` 专用的开关）。
    ///      · 本批同时补了**现身路径**的两处缺口（原先只有打出路径会真牺牲）：
    ///        ① `RevealCovert` 里 `SacrificeMany` 的受害者不再被当成"展示的手牌"通知对手；
    ///        ② 付费之后真的 `ResolveDeath`，并把张数记进 `ExtraSacrificedCount` / `StackEntry.EventAmount`；
    ///        ③ `RevealCovertWithExtraCostAsync`（联机）补了 `SacrificeMany` 的多选窗口，
    ///           否则联机现身时这笔额外费用会被**静默跳过**（不牺牲、也不减费）。
    /// </summary>
    public static class CQ012_shenyuanjuyinggailuonie_Effects
    {
        /// <summary>邪教徒角色指示物的模板 UID（`Cards/Data/PlayerCards/TK/TK008_xiejiaotu.tres`）。
        /// 与 `CQ011_baoluanshandongzhe_Effects.CultistTokenUid` 是同一个串，这里不跨文件引用以保持单卡自足。</summary>
        public const string CultistTokenUid = "TK008_xiejiaotu";

        public static void Register()
            => CardEffectFactory.Register("CQ012_shenyuanjuyinggailuonie", Build);

        private static void Build(PlayerCardData data)
        {
            // ---------- ① ② 手牌行动·先兆·准备步骤限一次·红红 ⇒ 目标地区生成邪教徒 ----------
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ012_1_OmenCultist",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.HandZone,              // 【K27】手牌行动
                ActivateWindow = "准备",                  // ⚠ 不含「行动」：准备步骤不是行动步骤
                OnlyPhases = PhaseGateRule.PreparePhaseName,
                Cost = 2,                                // 「…，2：」
                MaxUsesPerTurn = 1,                       // 「每回合只能发动一次」
                OmenReveal = true,                        // 「先兆（从手中展示此牌）」
                Forced = false,
                NeedsAreaTarget = true,                   // 「在**目标地区**生成」
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Condition = new EffectCondition
                {
                    Predicate = "AssetLoyaltyAtLeast",
                    Param = "颜色:红,2",                  // 「若你的资产区具有【红红】」
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        // [模板 UID] ; [数量] ; [落点＝本次选定的目标地区]
                        Args = new Array<string> { CultistTokenUid, "1", "目标地区" },
                    },
                },
                Duration = "瞬时",
                CardText = "行动，先兆（从手中展示此牌），2：若你的资产区具有【红红】，"
                         + "在目标地区生成一个邪教徒角色指示物。该能力只能在准备步骤发动且每回合只能发动一次。",
                FaqNote = "先兆＝发动时公开展示本卡（不改规则状态、不离开手牌）；限准备步骤、每回合一次；"
                        + "【红红】＝资产区颜色忠诚里红色点数 ≥2（两张红卡即够，与红色忠诚需求同一口径），"
                        + "不是「包含红色」；条件不成立时这条能力不能发动（不是「发动了却无事发生」）。",
            });

            // ---------- ③ 额外费用：牺牲 X 个角色 ⇒ 打出或付费现身费用 -X ----------
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.SacrificeMany,
                SacrificeCount = 0,                       // 0 ＝「X」：数量由玩家这一次选定（可为 0）
                Mandatory = false,                        // X 可为 0 ⇒ 一个都不牺牲也能打出/现身（只是不减费）
                DiscountEqualsSacrificeCount = true,      // 「所需费用减少X」
                Sacrifice = new SacrificeCostSpec(),      // 缺省口径：本方场上正面角色、不可暗藏者、不限地区
            };
        }
    }
}
