using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG013 玛丽·林德博格 效果（角色，人类/邪教徒；鸣钟教派；费用 2）。
    /// 卡文：**触发：每当另一个本方邪教徒进场时，若本方秘社上有【隐秘】，在该角色上放置一个时间标志。
    ///        快速行动，牺牲另一个邪教徒：本回合中你正面打出的下一张【鸣钟教派】牌或具有【血】图标的牌，
    ///        其所需费用减少2。**
    ///
    ///  ① 另一个本方邪教徒进场 → 时间标志：
    ///     · 时机 ＝ `EnterTriggerOther`（"另一个…进场"，与自身进场的 `EnterTrigger` 是两回事）；
    ///     · 门禁 ＝ `EventCardFilter="子类别:邪教徒"` ＋ `EventCardRelation="本方"` ＋ `EventCardExcludeSelf`
    ///       （卡文"**另一个**"⇒ 排除自己）+ `Condition=CouncilMarkAtLeast(隐秘,1)`（秘社上有【隐秘】才做）；
    ///     · 落点 ＝ `PlaceCounter{"时间标志","1","触发卡"}`——"**该角色**"＝推进场的那个角色，
    ///       走 `TriggerContextCard`（与 Seal/MoveToZone 的 `"触发卡"` 同口径），**不是**效果来源自己。
    ///  ② 快速行动，牺牲另一个邪教徒 → 下一张【鸣钟教派】或【血】图标牌费用 -2：
    ///     · 代价 ＝ `SacrificeCost{SubCategories=["邪教徒"], ExcludeSource=true}`（"另一个邪教徒"，
    ///       `SacrificeCostSpec` 早就有子类别与排除自身两个字段 ⇒ `NP55` 无需新增字段）；无合法候选 ⇒ 不可发动；
    ///     · 效果 ＝ `Gain{"费用减少","2","组织:鸣钟教派|域:血","一次性","打出"}`：
    ///       `CostModFilter` 的 `|` 是**或**语义（同一张牌不会被两条条件重复命中 ⇒ 不会叠成 -4），
    ///       `域:血` 命中【血】图标（`TryParseDomain` 接受"血"），`一次性` ＝"下一张"，
    ///       通道 `"打出"` ＝卡文"**正面打出**"（不含现身翻面）。
    /// </summary>
    public static class XG013_malilindeboge_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG013_malilindeboge", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 另一个本方邪教徒进场：秘社有【隐秘】⇒ 在该角色上放一个时间标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG013_1_TimeCounterOnOtherCultistEnter",
                CardText = "触发：每当另一个本方邪教徒进场时，若本方秘社上有【隐秘】，在该角色上放置一个时间标志。",
                Timing = EffectTiming.EnterTriggerOther,
                // 【B2-1·2026-11-26】「**在该角色上**放置一个时间标志」＝作用对象是**引发事件的卡**。
                // 进场类事件的 `TriggerContext.ContextCard` 缺省为 null（事件卡在 `SourceCard` 上）⇒
                // 不打开本开关时收集出的条目 `TargetCardUid` 为空，结算时 `PlaceCounter{"触发卡"}` 解析到 null，
                // 实测日志「PlaceCounter 未生效（对象为空或已经失效）」⇒ 卡文完全落空，而结构断言照样绿。
                TargetIsEventCard = true,
                EventCardFilter = "子类别:邪教徒",
                EventCardRelation = "本方",
                EventCardExcludeSelf = true,
                Forced = false,
                Condition = new EffectCondition
                {
                    Predicate = "CouncilMarkAtLeast",
                    PredicateAtTriggerOnly = true,
                    Param = $"{CouncilMarks.Secret},1",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "时间标志", "1", "触发卡" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "标志放在**推进场的那个邪教徒**身上（不是玛丽自己）；秘社没有【隐秘】时不放。",
            });

            // ② 快速行动，牺牲另一个邪教徒：下一张【鸣钟教派】/【血】图标牌费用 -2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG013_2_CostReduceForBellOrBlood",
                CardText = "快速行动，牺牲另一个邪教徒：本回合中你正面打出的下一张【鸣钟教派】牌或具有【血】图标的牌，其所需费用减少2。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速行动",
                Cost = 0,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                SacrificeCost = new SacrificeCostSpec
                {
                    SubCategories = new Array<string> { "邪教徒" },
                    ExcludeSource = true,      // "另一个"邪教徒
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "费用减少", "2", "组织:鸣钟教派|域:血", "一次性", "打出" },
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "只减**下一张**符合条件牌的**正面打出**费用（不含现身翻面）；"
                    + "两种条件任中其一即可，同一张牌不会叠成 -4。",
            });
        }
    }
}
