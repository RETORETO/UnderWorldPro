using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// 计划：贝奥武夫（事务卡 / 策略·计划）。
    ///
    /// 卡文：
    ///   结附于本方秘社
    ///   【隐秘】秘密计划
    ///   可推进
    ///   强制触发：达成推进5时，牺牲计划：贝奥武夫，消灭所有具有魔法领域图标的角色。
    ///
    /// 本文件承载**前置段**（结附落点／秘密计划／可推进）；「达成推进5时」见缺口清单：
    ///  · **缺推进标志放置的广播**——`TurnManager.AdvancePlan` 用 `CardInstance.AddCounter` 直接改字典，
    ///    没经过 `CardManager.AddCounter` ⇒ 不广播 `OnMarkerPlaced`，任何「达成推进N时」的触发都收不到。
    ///    机制侧改成走 `CardManager.AddCounter` 后，本条即可用
    ///    `OnMarkerPlaced` ＋ `EventCardMustBeSelf` ＋ 条件 `CardMarkerAtLeast{推进标志,5}` 落地。
    ///  · 动作侧本批已核过：群体 `Destroy`（`MassMode.AllInArea` ＋ `AllAreas`）＋「有魔法领域图标」筛选；需确认 `TargetSpec.Filter` 是否支持领域维度（现有筛选串族以 类别/子类别/费用 为主）。
    ///
    /// 落地十问要点：
    ///  · 「秘密计划 / 可推进 / 【隐秘】前缀」全是**卡数据**字段（`SecretPlan` /
    ///    `SecretPlanNeedsCovertMark` / `CanAdvance`），分别由 `SecretPlanRule` 与 `TurnManager.AdvancePlan` 读取；
    ///    写进 `EffectDataList` 会完全失效。
    ///  · 「结附于本方秘社」＝打出目标 `TargetKind.Council` ＋ `Friendly`（与 WM063 同款）。
    /// </summary>
    public static class WM047_jihuabeiaowufu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM047_jihuabeiaowufu", Build);

        private static void Build(PlayerCardData data)
        {
            // 「结附于本方秘社」
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Council,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
            };

            // 【隐秘】秘密计划（背面朝上结附在秘社上打出，效果照常生效）＋仅在有【隐秘】标志时允许秘密打出
            data.SecretPlan = true;
            data.SecretPlanNeedsCovertMark = true;

            // 可推进（`TurnManager.AdvancePlan` 的唯一判据）
            data.CanAdvance = true;

            // ④ 强制触发：达成推进5时，牺牲本卡，消灭所有具有魔法领域图标的角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM047_4_Advance5DestroyMagicDomain",
                CardText = "强制触发：达成推进5时，牺牲计划：贝奥武夫，消灭所有具有魔法领域图标的角色。",
                Timing = EffectTiming.OnMarkerPlaced,
                Forced = true,
                Scope = ZoneScope.AttachTarget,
                Condition = new EffectCondition
                {
                    Predicate = "CardMarkerAtLeast",
                    Param = "推进标志,5",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    MassMode = MassMode.AllInArea,
                    AllAreas = true,                 // 全场，不限本地区
                    MassSequential = true,           // 牺牲一次 + 逐张消灭
                    NeedsSelection = false,
                    // 「具有魔法领域图标的角色」＝`HasMagicDomainIcon`（实例 MagicDomains 非空，回退模板；
                    // 无领域卡的哨兵值 -1 不算任何领域，与 `DeckSearchFilter` 的 `无领域` 互为反面）
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.HasMagicDomainIcon },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Sacrifice },
                    new EffectAction { Verb = ActionVerb.Destroy, MassInArea = true },
                },
                Duration = "瞬时",
                FaqNote = "推进标志达到 5 个时强制触发：先牺牲本计划，再消灭全场所有具有魔法领域图标的角色"
                        + "（不分敌我、跨全部地区；无魔法领域图标的角色不受影响）。",
            });
        }
    }
}
