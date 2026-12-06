using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG048 铁龙拳击赛场 效果（附属，结附于本方秘社）。
    /// 卡文：**【隐秘】传闻　【暴露】非资产　结附于本方秘社　进场触发：进行一次隐秘对抗。
    ///        持续：在进行隐秘对抗时，你所展示的罪犯角色牌获得+X。X为该牌能力栏内印刷的
    ///        ［黑刀］和［白刀］能力图标数量之和。**
    ///
    /// 本轮落地 ①②③④⑤：
    ///  ① 【隐秘】传闻 —— 持续授予 `Keyword=传闻` ＋ `CouncilMark(隐秘,1)`
    ///     （传闻的触发形态由 `_triggerTemplates`（`传闻 → Famous()`）按运行期关键字合成；
    ///      前提另由 `FamousKeywordRule` 把门，卡侧不另写触发 —— 与 CQ032/CQ037 同源）；
    ///  ② 【暴露】非资产 —— `KeywordEffects.NonAsset` ＋ `CouncilMark(暴露,1)`。
    ///     前缀管辖按「**只修饰紧邻词条**」读（A11 已裁定；`【暴露】` 管 `非资产`）。
    ///  ③ 「结附于本方秘社」＝ `data.TargetRules = [TargetRule.Make(TargetKind.Council, Friendly)]`
    ///     （与 JC009 远东六号科研所同款：**结附限制是打出目标规则，不是效果条目**）。
    ///  ④ 「进场触发：进行一次隐秘对抗」＝ `Timing=EnterTrigger` ＋ `ActionVerb.SecretDuel`。
    ///     ⚠ 早先以为"附属的进场触发是否广播待核"——**该挂起理由作废**：JC009 就是
    ///     「结附于本方秘社 ＋ 进场触发」，用户 2026-11-17 明确指出早已实现。
    ///  ⑤ 「展示的罪犯角色牌 +X，X＝该牌印刷的［黑刀］+［白刀］图标数」
    ///     ＝ `SecretDuelShownBonusExpr = "计数:图标:黑刀,白刀:目标:印刷"`（`NP62`）。
    ///     三处细节都不能省：
    ///      · `目标` —— 求值对象是**本次展示的那张牌**（`PersistentShownBonus` 已把 `Target=shown`），
    ///        不是本卡；写成 `自身` 会变成"按铁笼拳击赛场自己的图标数加"，永远 0。
    ///      · `印刷` —— 卡文写"能力栏内印刷的"，运行期被光环授予的图标**不算**。
    ///      · `SecretDuelShownBonusFilter = "子类别:罪犯;类别:角色"` —— 「罪犯**角色**牌」两个限定都要，
    ///        只写子类别会把非角色的罪犯附属/事务牌一并加成。
    /// </summary>
    public static class XG048_tielongquanjisaichang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG048_tielongquanjisaichang", Build);

        private static void Build(PlayerCardData data)
        {
            // ③ 结附于本方秘社（打出的目标规则，与 JC009 同款）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ① 【隐秘】传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG048_1_FamousIfSecret",
                CardText = "【隐秘】传闻",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "传闻", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "秘社上有【隐秘】标志时才是传闻（结附在秘社上的附属按其所在区登记）。",
            });

            // ② 【暴露】非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "XG048_2_NonAssetIfExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.ContinuousPrereq = "本方秘社有【暴露】标志";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            nonAsset.FaqNote = "按「前缀只修饰紧邻词条」读（A11 已裁定）：有【暴露】标志时才是非资产。";
            data.EffectDataList.Add(nonAsset);

            // ④ 进场触发：进行一次隐秘对抗
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG048_4_SecretDuelOnEnter",
                CardText = "进场触发：进行一次隐秘对抗。",
                Timing = EffectTiming.EnterTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "本卡结附于秘社、不占地区；隐秘对抗按常规流程比点数（印刷费用 ＋ 隐秘能力值）。",
            });

            // ⑤ 持续：进行隐秘对抗时，你展示的罪犯角色牌 +X（X＝该牌印刷的黑刀+白刀图标数）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG048_5_ShownOutlawBonus",
                CardText = "持续：在进行隐秘对抗时，你所展示的罪犯角色牌获得+X，" +
                           "X 为该牌能力栏内印刷的［黑刀］和［白刀］能力图标数量之和。",
                Timing = EffectTiming.Continuous,
                ContinuousEffect = "隐秘对抗展示加成",
                // 筛选的两个限定都要：子类别＝罪犯（卡文"罪犯"），类别＝角色（卡文"角色牌"）。
                SecretDuelShownBonusFilter = "子类别:罪犯;类别:角色",
                // 求值对象＝本次展示的那张牌（`PersistentShownBonus` 把 shown 放进 Target）；
                // 末段「印刷」＝只数卡面印刷值，不数运行期授予的图标。
                SecretDuelShownBonusExpr = "计数:图标:黑刀,白刀:目标:印刷",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "X 按**被展示那张牌自己的**印刷图标数算，不是按本卡的图标数；" +
                          "运行期被光环授予的黑刀/白刀**不计入**（卡文写「印刷的」）。",
            });
        }
    }
}
