using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH011 窥秘灵能者（角色 / 人类·超能力者 / 猎魔人 / 费用 4 / 红忠诚 1 / 心灵领域 / 战力 1 / 势力 1 / 防御 1）。
    ///
    /// 卡文（以 `BH011_kuimilingnengzhe.tres` 原文为准）：
    /// **威名
    ///   触发：当你因威名能力在一个地区上放置本方势力标志时，抓一张牌。
    ///   持续：若你的资产区内有【心心】，所有本方威名角色获得［白眼］。**
    ///
    /// 落地要点：
    ///  · ① 固有「威名」＝ 无条件持续关键字声明（`BH011_1a_WeiMingKeyword`）＋ `KeywordEffects.WeiMing()`
    ///    （`BH011_1b_WeiMing`；`TriggerRegistry` 对固有关键字跳过运行期合成）；
    ///  · ② 触发（`BH011_2_OnWeiMingDraw1`）：`OnMarkerPlaced` ＋ `RequiredPlacementSourceTags = PlacementDedupTags.WeiMing`
    ///    ＋ `Condition = TriggerBySelf` ＋ `Draw{"1"}`（仅响应本方因威名放置势力标志，不响应声望/智谋/普通放置或 BH010 额外放置）；
    ///  · ③ 持续光环（`BH011_3_MindMindAuraWeiMingWhiteEye`）：
    ///      - `IsAura = true` ＋ `AuraKeyByEffect = true` ＋ `AuraFiltersApplyToSource = true`（卡文写「所有本方威名角色」，含自身）；
    ///      - `AuraRelation = "本方"` ＋ `AuraFilterKeyword = "威名"`（走 `HasCurrentKeyword`，覆盖固有与运行期授予的威名角色）；
    ///      - `PrereqSpec = DomainLoyalty(MagicDomain.Mind, Amount = 2, Zone = CardZone.AssetZone)`（资产区内【心心】）；
    ///      - 双通道授予 `Icon:白眼` ＋ `Attribute:先手调查`。
    /// </summary>
    public static class BH011_kuimilingnengzhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH011_kuimilingnengzhe", Build);

        private static void Build(PlayerCardData data)
        {
            // ①-a 威名（固有关键字声明）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH011_1a_WeiMingKeyword",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：威名（战斗对抗获胜后在本地区放置一个本方势力标志）",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "威名", Amount = 1 },
                },
                CardText = "威名",
                FaqNote = "固有威名关键字声明；触发本体由 BH011_1b_WeiMing 承担，`TriggerRegistry` 不重复合成。",
            });

            // ①-b 威名（战斗对抗获胜触发本体）
            var weiMing = KeywordEffects.WeiMing();
            weiMing.EffectId = "BH011_1b_WeiMing";
            data.EffectDataList.Add(weiMing);

            // ② 触发：当你因威名能力在一个地区上放置本方势力标志时，抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH011_2_OnWeiMingDraw1",
                Timing = EffectTiming.OnMarkerPlaced,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                RequiredPlacementSourceTags = PlacementDedupTags.WeiMing,
                Condition = new EffectCondition { Predicate = "TriggerBySelf" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                CardText = "触发：当你因威名能力在一个地区上放置本方势力标志时，抓一张牌。",
                FaqNote = "仅监听本方因威名能力放置势力标志；敌方威名、声望/智谋/普通效果放置以及 BH010 额外放置均不触发。",
            });

            // ③ 持续：若你的资产区内有【心心】，所有本方威名角色获得［白眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH011_3_MindMindAuraWeiMingWhiteEye",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                IsAura = true,
                AuraKeyByEffect = true,
                AuraFiltersApplyToSource = true,
                AuraRelation = "本方",
                AuraFilterKeyword = "威名",
                ContinuousPrereq = "资产区心灵领域忠诚≥2",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.DomainLoyalty,
                    Domain = MagicDomain.Mind,
                    Amount = 2,
                    Zone = CardZone.AssetZone,
                },
                ContinuousEffect = "若你的资产区内有【心心】，所有本方威名角色获得［白眼］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "白眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "先手调查", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：若你的资产区内有【心心】，所有本方威名角色获得［白眼］。",
                FaqNote = "本方资产区具至少 2 点心灵领域（【心心】）时生效，涵盖本方全部具威名关键词的正面角色（含自身与运行期获授威名者）；心灵不足 2 点时自动撤销。",
            });
        }
    }
}
