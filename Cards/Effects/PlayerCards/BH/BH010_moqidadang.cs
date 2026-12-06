using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH010 默契搭档（角色 / 人类·猎手 / 猎魔人 / 费用 3 / 红忠诚 1 / 战力 2 / 防御 1）。
    ///
    /// 卡文（以 `BH010_moqidadang.tres` 原文为准）：
    /// **威名　触发：当你因威名能力在一个地区上放置本方势力标志时，额外放置一个本方势力标志。**
    ///
    /// 落地要点（严格按 `BH-R01` 裁定 A）：
    ///  · ① 固有「威名」＝ 无条件持续关键字声明（`BH010_1a_WeiMingKeyword`）＋ `KeywordEffects.WeiMing()`
    ///    （`BH010_1b_WeiMing`；`TriggerRegistry` 对固有关键字跳过运行期合成，防双触发）；
    ///  · ② 独立触发（`BH010_2_OnWeiMingPlaceExtraPowerMark`）：
    ///      - `Timing = EffectTiming.OnMarkerPlaced` ＋ `Scope = ZoneScope.AreaZone` ＋ `Forced = false`；
    ///      - `RequiredPlacementSourceTags = PlacementDedupTags.WeiMing`（仅响应携带威名来源标签的势力标志放置）；
    ///      - `Condition = TriggerBySelf`（仅响应本方放置的势力标志，敌方威名不触发）；
    ///      - 动作 `PlaceToken{"势力标志", "1", "", "目标地区"}`：落点取事件发生地区（`TargetAreaId`），
    ///        且 `Args[2] = ""` 不带威名去重与来源标签，从而绕过威名每对抗 1 枚的去重桶正常放置额外 1 枚，
    ///        同时避免自身或双默契搭档无限循环（也不二次触发 `BH011`/`BH055`）。
    /// </summary>
    public static class BH010_moqidadang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH010_moqidadang", Build);

        private static void Build(PlayerCardData data)
        {
            // ①-a 威名（固有关键字声明）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH010_1a_WeiMingKeyword",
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
                FaqNote = "固有威名关键字声明；触发本体由 BH010_1b_WeiMing 承担，`TriggerRegistry` 不重复合成。",
            });

            // ①-b 威名（战斗对抗获胜触发本体）
            var weiMing = KeywordEffects.WeiMing();
            weiMing.EffectId = "BH010_1b_WeiMing";
            data.EffectDataList.Add(weiMing);

            // ② 触发：当你因威名能力在一个地区上放置本方势力标志时，额外放置一个本方势力标志（BH-R01 裁定 A）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH010_2_OnWeiMingPlaceExtraPowerMark",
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
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "1", "", "目标地区" },
                    },
                },
                Duration = "瞬时",
                CardText = "触发：当你因威名能力在一个地区上放置本方势力标志时，额外放置一个本方势力标志。",
                FaqNote = "BH-R01 裁定 A：独立入堆叠触发；仅响应本方因威名放置势力标志，在对应地区额外放置 1 枚不带威名来源/去重标签的本方势力标志（防无限循环且绕过威名去重桶）。",
            });
        }
    }
}
