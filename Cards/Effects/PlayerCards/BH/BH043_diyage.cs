using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH043 蒂亚戈（角色 / 人类·罪犯 / 方碑序列 / 独有“蒂亚戈” / 费用 5 / 黑忠诚 1 / 先手调 3 / 战 2 / 防 2）。
    ///
    /// 卡文（以 `BH043_diyage.tres` 原文为准）：
    /// **智谋　不能被锁定
    ///   持续：若本方秘社上有【隐秘】，则所有本方【黑】角色和罪犯角色的［白眼］能力图标替换为［黑眼］。
    ///   快速行动，横置，弃一张牌：潜伏。**
    ///
    /// 落地要点（严格按 `BH-R08` 裁定 A）：
    ///  · ①-a/b 固有「智谋」＝ 无条件持续关键字声明（`BH043_1a_ZhiMouKeyword`）＋ `KeywordEffects.ZhiMou()`
    ///    （`BH043_1b_ZhiMou`；`TriggerRegistry` 对固有关键字跳过运行期合成，防双触）；
    ///  · ①-c 「不能被锁定」（`BH043_1c_CannotBeLocked`）：`Static` ＋ `StaticKind.CannotBeLocked`，
    ///    仅在 `CardManager.AddCounter` 动作层拦截 `"锁定标志"`/`"锁定标记"`，不拦成为目标；
    ///  · ② 持续图标替换（`BH043_2_SecretRewriteWhiteEyeToBlackEye`）：
    ///    `PrereqSpec{ CouncilMark, CouncilMarks.Secret, 1 }` ＋
    ///    `IconRewriteSpec{ SrcIcons = ["白眼"], DstIcon = "黑眼", Victim = AllyCharactersOfColorOrSubCategory, Param = "黑|罪犯" }`
    ///    （覆盖本方【黑】色角色 ∪ 本方罪犯角色，含蒂亚戈自身，秘社移除【隐秘】后自动精确还原）；
    ///  · ③ 快速行动（`BH043_3_QuickTapDiscardLatent`）：`CharacterActivated` ＋ `ActivateWindow = "快速"` ＋
    ///    `ActivateCondition = "横置本角色"` ＋ `CardCost{ FromZone = "手牌", Count = 1, Mandatory = true, AsDiscard = true }`
    ///    ＋ `ActionVerb.Latent`（带 `RequireSourceVersionUnchanged = true`）。
    /// </summary>
    public static class BH043_diyage_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH043_diyage", Build);

        private static void Build(PlayerCardData data)
        {
            // ①-a 智谋（固有关键字声明）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH043_1a_ZhiMouKeyword",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：智谋（调查对抗获胜后在本地区放置一个本方势力标志）",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "智谋", Amount = 1 },
                },
                CardText = "智谋",
                FaqNote = "固有智谋关键字声明；触发本体由 BH043_1b_ZhiMou 承担，`TriggerRegistry` 不重复合成。",
            });

            // ①-b 智谋（调查对抗获胜触发本体）
            var zhiMou = KeywordEffects.ZhiMou();
            zhiMou.EffectId = "BH043_1b_ZhiMou";
            data.EffectDataList.Add(zhiMou);

            // ①-c 不能被锁定（BH-R08 裁定 A：仅动作层拦截放锁定标志，不拦成为目标）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH043_1c_CannotBeLocked",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AreaZone,
                Duration = "常驻",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.CannotBeLocked, Param = "" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                CardText = "不能被锁定",
                FaqNote = "BH-R08 裁定 A：正面在场时拦截所有对本卡放置「锁定标志／锁定标记」的动作，但仍可成为放置锁定标志卡牌或能力的目标（其他独立副效果照常结算）。",
            });

            // ② 持续：若本方秘社上有【隐秘】，则所有本方【黑】角色和罪犯角色的［白眼］能力图标替换为［黑眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH043_2_SecretRewriteWhiteEyeToBlackEye",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "所有本方【黑】角色和罪犯角色的［白眼］能力图标替换为［黑眼］",
                IconRewrites = new Array<IconRewriteSpec>
                {
                    new IconRewriteSpec
                    {
                        SrcIcons = new Array<string> { "白眼" },
                        DstIcon = "黑眼",
                        Victim = IconRewriteVictim.AllyCharactersOfColorOrSubCategory,
                        Param = "黑|罪犯",
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：若本方秘社上有【隐秘】，则所有本方【黑】角色和罪犯角色的［白眼］能力图标替换为［黑眼］。",
                FaqNote = "命中本方【黑】色角色 ∪ 本方罪犯角色的正面角色（含自身），将先手调查［白眼］替换为调查［黑眼］；本方秘社失去【隐秘】或蒂亚戈离场/潜伏时精确还原。",
            });

            // ③ 快速行动，横置，弃一张牌：潜伏
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH043_3_QuickTapDiscardLatent",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                Cost = 0,
                ActivateCondition = "横置本角色",
                Forced = false,
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    HostSelf = false,
                    Count = 1,
                    Mandatory = true,
                    AsDiscard = true,
                },
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Latent,
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动，横置，弃一张牌：潜伏。",
                FaqNote = "须未横置且手牌至少 1 张方可发动；支付代价横置自身并弃置 1 张手牌（广播 OnDiscard），结算时令蒂亚戈潜伏（保持横置状态）。",
            });
        }
    }
}
