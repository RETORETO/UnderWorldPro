using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH055 名利场（附属 / 政治 / 中立 / 费用 4）。
    ///
    /// 卡文（以 `BH055_minglichang.tres` 原文为准）：
    /// **结附于本方秘社
    ///   触发：当你因声望或威名能力在一个地区上放置本方势力标志时，将你牌库顶的一张牌正面横置置入你的资产区作为一个资产。**
    ///
    /// 落地要点（严格按 `BH-R01` 裁定 A）：
    ///  · ① 结附于本方秘社 ＝ `TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly)`；
    ///  · ② 触发（`BH055_1_OnRenownOrWeiMingDeckTopToTappedAsset`）：
    ///      - `Timing = EffectTiming.OnMarkerPlaced` ＋ `Scope = ZoneScope.AttachTarget` ＋ `Forced = false`；
    ///      - `RequiredPlacementSourceTags = PlacementDedupTags.Renown + "," + PlacementDedupTags.WeiMing`
    ///        （仅响应声望或威名能力放置的势力标志；智谋、普通效果或 `BH010` 额外放置均不触发）；
    ///      - `Condition = TriggerBySelf`（仅响应本方放置，敌方声望/威名不触发）；
    ///      - 动作 `MoveToZone{"牌库顶", "资产区", "正面", "横置"}`（正面且横置置入控制者资产区，空牌库安全跳过）。
    /// </summary>
    public static class BH055_minglichang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH055_minglichang", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH055_1_OnRenownOrWeiMingDeckTopToTappedAsset",
                Timing = EffectTiming.OnMarkerPlaced,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                RequiredPlacementSourceTags = PlacementDedupTags.Renown + "," + PlacementDedupTags.WeiMing,
                Condition = new EffectCondition { Predicate = "TriggerBySelf" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "牌库顶", "资产区", "正面", "横置" },
                    },
                },
                Duration = "瞬时",
                CardText = "触发：当你因声望或威名能力在一个地区上放置本方势力标志时，将你牌库顶的一张牌正面横置置入你的资产区作为一个资产。",
                FaqNote = "仅响应本方因声望或威名能力在地区上放置势力标志（智谋、普通放置及 BH010 额外放置均不触发）；将控制者牌库顶 1 张牌正面横置置入资产区（牌库空则无事发生）。",
            });
        }
    }
}
