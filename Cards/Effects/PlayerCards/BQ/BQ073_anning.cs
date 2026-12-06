using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ073 安宁（事务 / 法术·心灵 / 费用 2 / 圣贤）。
    /// 卡文：
    ///   【暴露】非资产 只能在行动阶段打出。
    ///   快速行动：将具有［黑刀］或［白刀］能力图标的目标角色洗入其拥有者的牌库。
    ///
    /// 实现要点：
    ///  ① `【暴露】非资产`：`KeywordEffects.NonAsset()` ＋ `PrereqKind.CouncilMark(Exposed, 1)`（同 BQ010）。
    ///  ② `只能在行动阶段打出` ＋ `快速行动`：
    ///     · `data.LimitToActionPhaseOnly = true`（标记卡文"只能在行动阶段打出"）；
    ///     · `OnSorceryCast` 效果声明 `PlayTiming = PlayTiming.Response` ＋ `OnlyPhases = PhaseGateRule.ActionPhaseName`；
    ///     · 由 `PhaseGateRule.IsCardPlayExcluded` 对 `OnSorceryCast` 校验 `OnlyPhases`，使本卡在非行动阶段不可打出、
    ///       在行动阶段（先手/后手行动步骤，无论堆叠是否为空）可正常以快速响应时机打出。
    ///  ③ 目标与动作：`TargetKind.Character` ＋ `AllAreas = true` ＋ `CanTargetSelf = true` ＋
    ///     `TargetRestriction.HasAbilityIcon("黑刀,白刀")`（当前有效黑刀/白刀任一即可）；动作 `ShuffleIntoDeck{"目标"}`。
    /// </summary>
    public static class BQ073_anning_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ073_anning", Build);

        private static void Build(PlayerCardData data)
        {
            data.LimitToActionPhaseOnly = true;

            // ① 【暴露】非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ073_1_NonAssetIfExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.ContinuousPrereq = "本方秘社有【暴露】标志";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            nonAsset.FaqNote = "本方秘社上有【暴露】标志时本卡才具有「非资产」；无【暴露】时可用于建立资产。";
            data.EffectDataList.Add(nonAsset);

            // ② 只能在行动阶段打出。快速行动：将具有［黑刀］或［白刀］能力图标的目标角色洗入其拥有者的牌库。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ073_2_QuickActionPhaseShuffleBladeChar",
                CardText = "只能在行动阶段打出。快速行动：将具有［黑刀］或［白刀］能力图标的目标角色洗入其拥有者的牌库。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                OnlyPhases = PhaseGateRule.ActionPhaseName,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    AllAreas = true,
                    CanTargetSelf = true,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.HasAbilityIcon,
                    },
                    Param = "黑刀,白刀",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.ShuffleIntoDeck,
                        Args = new Array<string> { "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅限行动阶段（先手/后手行动步骤）以快速行动时机打出，可响应堆叠；"
                        + "不限敌我与地区，指定当前具有［黑刀］或［白刀］能力图标的正面角色洗入其拥有者牌库。",
            });
        }
    }
}
