using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ024 卡门 效果（角色，费用 1 ＋ 蓝忠诚；人类/罪犯；防御 1）。
    /// 卡文：**非资产　【隐秘】撤回
    ///        额外费用：你可以支付3。
    ///        进场触发：若已支付该牌的额外费用，或你的隐秘等级高于敌方玩家，
    ///                  则你获得目标印刷费用小于或等于3的附属之操控权，你可以为该附属重新选择结附目标。**
    ///
    /// 四条：
    ///  ① 非资产（`KeywordEffects.NonAsset()`）；
    ///  ② 【隐秘】撤回 —— 照 CQ037 的"带前提关键词"写法（`Continuous` ＋ `PrereqSpec=CouncilMark(隐秘)`）；
    ///  ③ 额外费用「你可以支付 3」＝**新种类** `ExtraCostKind.PayFixedMana`：
    ///     · 不复用 `PayTargetCost`：那个先取 `targetCardUid`，没有目标直接判失败——
    ///       而本卡的额外费用与目标无关，是"付 3 点"本身；
    ///     · `Mandatory=false` ⇒ 不付照样能打出，只是不解锁后半句（凭据 `ExtraCostPaid` 保持 false）。
    ///  ④ 进场触发：条件 `已支付额外费用||隐秘等级高于敌方玩家`（多谓词 OR，先例 `&`/`||` 语法），
    ///     目标＝印刷费用 ≤3 的附属（`Filter="费用<=3"` 走 `DeckSearchFilter` 语法），
    ///     动作＝`GainControl{"目标","常驻"}`（永久获得操控权，不是"直到回合结束"）。
    ///     取得操控权后可按该目标附属自身的结附规则重新选择宿主。
    /// </summary>
    public static class CQ024_kamen_Effects
    {
        /// <summary>额外费用金额（卡文「你可以支付3」）。</summary>
        public const int ExtraPayAmount = 3;

        /// <summary>可获得操控权的附属印刷费用上限（卡文「小于或等于3」）。</summary>
        public const string AttachmentCostFilter = "费用<=3";

        public static void Register()
            => CardEffectFactory.Register("CQ024_kamen", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "CQ024_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 【隐秘】撤回 —— 前提：本方秘社上有【隐秘】标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ024_2_WithdrawIfSecret",
                CardText = "【隐秘】撤回",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】撤回",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "撤回", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时才具有撤回；标志消失即失去。",
            });

            // ③ 额外费用：你可以支付 3（不付照样打出，只是不解锁 ④）
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.PayFixedMana,
                FixedAmount = ExtraPayAmount,
                Mandatory = false,          // 「你可以」
            };

            // ④ 进场触发：已付额外费用 或 隐秘等级更高 ⇒ 获得目标附属操控权
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ024_4_GainAttachmentControl",
                CardText = "进场触发：若已支付该牌的额外费用，或你的隐秘等级高于敌方玩家，"
                         + "则你获得目标印刷费用小于或等于3的附属之操控权，你可以为该附属重新选择结附目标。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,                       // 「进场触发」非「进场强制触发」（§8.3.3）
                Condition = new EffectCondition
                {
                    // 多谓词 OR：两个前提任一成立即可（`||` 优先级低于 `&`）
                    Predicate = "已支付额外费用||隐秘等级高于敌方玩家",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Attachment,
                    NeedsSelection = true,
                    Filter = AttachmentCostFilter,    // 印刷费用 ≤3
                    StructuredFilter = true,
                },
                Actions = new Array<EffectAction>
                {
                    // 「常驻」＝永久获得操控权（缺省是"直到回合结束"，必须显式写）
                    new EffectAction
                    {
                        Verb = ActionVerb.GainControl,
                        Args = new Array<string> { "目标", "常驻" },
                    },
                    new EffectAction { Verb = ActionVerb.ReattachTarget },
                },
                Duration = "瞬时",
            });
        }
    }
}
