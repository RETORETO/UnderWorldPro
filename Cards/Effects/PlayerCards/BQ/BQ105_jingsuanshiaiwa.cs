using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ105 精算师爱娃（角色 / 人类·雇员 / 费用 2 / 中立 / 副名：运营总监 / 独有：爱娃）。
    /// 卡文：**非资产　公开
    ///        持续：你所打出的设施附属牌或副名为圣甲虫产业的附属牌，其所需费用减少1。**
    ///
    /// 实现要点：
    ///  ① 非资产：`KeywordEffects.NonAsset()`。
    ///  ② 公开：`KeywordEffects.Public()`。
    ///  ③ 持续减费：`ContinuousCostModSpec{ Amount = 1, CostScope = "打出", PerTurn = false,
    ///     Filter = "类别:附属;子类别:设施|类别:附属;副名:圣甲虫产业" }`。
    ///     ⚠ 筛选串故意把 `类别:附属` 写在各 `|` 分段之首（而不是 `副名:圣甲虫产业;类别:附属`）：
    ///       `CostModFilter.MatchesSingle` 先判 `StartsWith("副名:")` 再判 `Contains(';')`，
    ///       若以 `副名:` 开头会把整段 `"圣甲虫产业;类别:附属"` 当成副名字面量导致永不命中；
    ///       以 `类别:附属;` 开头则稳定进入 `DeckSearchFilter.Matches` 做 AND 匹配，`|` 保持 OR 且同牌不双减。
    ///     ⚠ 卡文未写「每回合第一张」，故显式 `PerTurn = false`（`ContinuousCostModSpec.PerTurn` 默认 true）。
    /// </summary>
    public static class BQ105_jingsuanshiaiwa_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ105_jingsuanshiaiwa", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ105_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 公开
            var pub = KeywordEffects.Public("BQ105_2_Public");
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ③ 持续：打出的设施附属牌或副名为圣甲虫产业的附属牌费用 -1（不限回合次数）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ105_3_ReduceFacilityOrScarabAttachmentCost",
                CardText = "持续：你所打出的设施附属牌或副名为圣甲虫产业的附属牌，其所需费用减少1。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "你所打出的设施附属牌或副名为圣甲虫产业的附属牌，其所需费用减少1",
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    Amount = 1,
                    CostScope = "打出",
                    PerTurn = false,
                    Filter = "类别:附属;子类别:设施|类别:附属;副名:圣甲虫产业",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "设施附属牌或副名为「圣甲虫产业」的附属牌（两者同时满足仍只减 1）打出费用均减少 1，不限每回合张数；仅作用于「打出」通道。",
            });
        }
    }
}
