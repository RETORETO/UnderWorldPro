using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ033 慈悲 效果（事务卡，法术/心灵，圣贤，费用 4）。
    /// 卡文：**行动：选择目标地区，将该地区上的所有具有［黑刀］和［白刀］能力图标的角色洗入其拥有者的牌库。**
    ///
    /// 实现：
    ///  · 事务卡打出即结算 ＝ `OnSorceryCast`；「行动」＝ `PlayTiming.MainPhase`。
    ///  · 目标 ＝ `Kind=Area`（"**选择目标地区**"，入堆叠时锁定 `TargetAreaId`）。
    ///  · 群体不是 `MassMode`：`ShuffleIntoDeck` 的来源写法 `"目标地区角色"` **自带**地区集合
    ///    （`GetZoneCards(AreaZone, 0, areaUid)`），逐个筛、逐张搬、最后按涉及的牌库各洗一次。
    ///  · 筛选 ＝ `"实际图标:黑刀,白刀"`——**段内 `,` 是 OR**（任一图标即可），`;` 段之间才是 AND。
    ///    用户 2026-11-09 裁定：卡文「具有［黑刀］**和**［白刀］能力图标的角色」按**并集**实现
    ///    （英文版为两类图标角色的并集）；原先写成 `"图标:黑刀;图标:白刀"`（AND）会漏掉"只有其中一个"的角色。
    ///    【2026-11-19·裁定 R13】"具有"＝**当前最终结果**（印刷 ＋ 授予 ＋ 标志 − 失去 ＋ 转换），
    ///    不是"印刷值 ∪ 授予账本"的旧并集 ⇒ 必须走 `实际图标:`（`IconCountRule.CountOnCard`），
    ///    不能走旧的 `图标:`（`DeckSearchFilter.MatchesIcon`：先看 `HasIcon` 账本、再看印刷，
    ///    **看不到"失去"与"转换"** ⇒ 被 XQ030 抹掉黑白刀的角色仍会被错误洗回）。
    ///  · 目的地 ＝ **各卡的拥有者**牌库（`ReturnCardToDeck(card.OwnerId)`，唯一收口）。
    /// </summary>
    public static class XQ033_cibei_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ033_cibei", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ033_1_ShuffleBladeCharactersInTargetArea",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,       // 「行动」
                Forced = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Area,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.ShuffleIntoDeck,
                        Args = new Array<string>
                        {
                            "目标地区角色",
                            // 段内 `,` ＝ **OR**：具有［黑刀］**或**［白刀］任一即可（用户 2026-11-09 裁定）。
                            // 【2026-11-19·裁定 R13】`实际图标:` ＝ 当前最终结果（含失去与转换），不是旧账本并集。
                            "实际图标:黑刀,白刀",
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "选择目标地区：该地区上具有［黑刀］或［白刀］（任一）能力图标的角色，各自洗回其拥有者的牌库。",
            });
        }
    }
}
