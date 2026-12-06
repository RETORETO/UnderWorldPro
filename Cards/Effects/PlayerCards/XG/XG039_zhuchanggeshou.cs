using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG039 驻唱歌手 效果（角色，费用 4；人类/艺术家/演出）。
    /// 卡文：**【隐秘】声望　持续：每个回合中你所打出或付费翻面的第一张印刷费用大于或等于6的牌，
    ///        其所需费用减少2。**
    ///
    /// 本轮落地 ①②：
    ///  ① 【隐秘】声望 —— 持续授予 **`Keyword=声望`** ＋ `CouncilMark(隐秘,1)`。
    ///     授关键字而不是塞 `KeywordEffects.Renown()`（那条是 `OnPowerCombatEnded` 的触发条目，
    ///     给"卡面固有词条"用；在它上面挂 `PrereqSpec` 不会门控）。运行期授予的关键字由
    ///     `_triggerTemplates`（`声望 → Renown()`）合成触发，前提由账本把门。
    ///  ② 「每回合第一张印刷费用 ≥6 的牌，费用减2」（NP61）：
    ///     `ContinuousCostMod{Amount=2, Filter="费用:>=6", CostScope="打出,现身", PerTurn=true}`。
    ///      · `费用:>=6` 是本轮给 `CostModFilter` 新增的**印刷费用区间**词项（读 `PlayerTemplate.Cost`）；
    ///      · `CostScope="打出,现身"` 用既有 JC055② 的**组合通道**语法，两条支付通道都能享受；
    ///      · "第一张"的**共享计数**不需要额外账本：组合成一条 `TimedMod` 后 `ConsumedTurn` 只有一个，
    ///        任一条通道用掉后本回合两条都不再减（下回合自动恢复）。
    /// </summary>
    public static class XG039_zhuchanggeshou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG039_zhuchanggeshou", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG039_1_RenownIfSecret",
                CardText = "【隐秘】声望",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "声望",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "秘社上有【隐秘】标志时才是声望角色（既参与声望计数，也合成声望触发）。",
            });

            // ② 每回合第一张印刷费用 ≥6 的牌（打出或付费翻面）费用 -2（NP61）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG039_2_DiscountFirstBigCardPerTurn",
                CardText = "持续：每个回合中你所打出或付费翻面的第一张印刷费用大于或等于6的牌，其所需费用减少2。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "每回合第一张 ≥6 费牌费用 -2",
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    Amount = 2,                        // 正值＝减费
                    Filter = "费用:>=6",               // NP61 新增的印刷费用区间词项
                    CostScope = "打出,现身",           // 组合通道：两条支付通道都能享受
                    PerTurn = true,                    // 每回合可再生的一次性（下回合自动恢复）
                    ConsumeOnMatchingPlay = true,
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只有**印刷费用 ≥6** 的牌才消费这张『第一张』；打出与付费翻面共用同一份计数，" +
                          "任一条通道用掉后本回合另一条也不再减（下回合恢复）。",
            });
        }
    }
}
