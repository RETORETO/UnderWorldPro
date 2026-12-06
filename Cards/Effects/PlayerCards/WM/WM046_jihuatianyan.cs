using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// 计划：天眼（事务卡 / 策略·计划）。
    ///
    /// 卡文：
    ///   结附于本方秘社
    ///   【隐秘】秘密计划
    ///   可推进
    ///   强制触发：达成推进2时，牺牲计划：天眼，抓X张牌，X等于场上有锁定标志的角色和暗藏者数量之和。
    ///
    /// 本文件承载**前置段**（结附落点／秘密计划／可推进）＋「达成推进2时」：
    ///  · 触发点：`TurnManager.AdvancePlan` 的第 7 步已改为走 `CardManager.AddCounter`
    ///    ⇒ 会广播 `OnMarkerPlaced`（2026-11-10 用户裁定为 BUG 后修复，原备注"不广播"已过期）。
    ///    条件用 `CardMarkerAtLeast{推进标志,2}`（"卡上至少 N 个推进标志"），
    ///    与 WM010/WM045/WM047 同款写法。
    ///  · 取值：「X＝场上有锁定标志的角色**和**暗藏者数量之和」＝`计数:有标志角色:全场:锁定标志`
    ///    —— 该计数器按 `IsCovert || 有效类别含角色` 筛，"角色和暗藏者"正是这一个并集
    ///    （同一张卡只算一次，天然等于"两者之和"）。原备注"缺这个维度"是批C 之前的旧状态。
    ///
    /// 落地十问要点：
    ///  · 「秘密计划 / 可推进 / 【隐秘】前缀」全是**卡数据**字段（`SecretPlan` /
    ///    `SecretPlanNeedsCovertMark` / `CanAdvance`），分别由 `SecretPlanRule` 与 `TurnManager.AdvancePlan` 读取；
    ///    写进 `EffectDataList` 会完全失效。
    ///  · 「结附于本方秘社」＝打出目标 `TargetKind.Council` ＋ `Friendly`（与 WM063 同款）。
    /// </summary>
    public static class WM046_jihuatianyan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM046_jihuatianyan", Build);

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

            // ④ 强制触发：达成推进2时，牺牲本卡，抓 X 张牌（X＝场上带锁定标志的角色＋暗藏者数）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM046_4_Advance2SacrificeDrawX",
                CardText = "强制触发：达成推进2时，牺牲计划：天眼，抓X张牌，X等于场上有锁定标志的角色和暗藏者数量之和。",
                Timing = EffectTiming.OnMarkerPlaced,     // "达成推进N时"＝卡上有 N 个推进标志
                Forced = true,                             // 卡文写"强制触发"，没有"你可以"
                Scope = ZoneScope.AttachTarget,            // 本卡是结附在秘社上的附属
                Condition = new EffectCondition
                {
                    Predicate = "CardMarkerAtLeast",
                    Param = "推进标志,2",
                },
                // X＝全场"有锁定标志的角色和暗藏者"（`IsCovert || 角色` 的并集，同一张卡只算一次）
                ValueExpr = "计数:有标志角色:全场:锁定标志",
                // 【NW04·2026-12-01】卡文是"**牺牲**计划：天眼，抓 X 张牌"——**牺牲是无条件的**，
                // X 只决定抓几张。场上一个锁定标志都没有 ⇒ X＝0 ⇒ 仍要牺牲，只是抓 0 张。
                // 不加这个开关，收集期（`TriggerRegistry`）与结算期（`EffectEngine`）都会把 X＝0
                // 判成 `Blocked` 而**整条不发动** ⇒ 计划永远留在秘社上，与卡文直接冲突。
                AllowZeroValue = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 先牺牲本卡（卡文顺序），再按 X 抓牌
                    new EffectAction { Verb = ActionVerb.Sacrifice },
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "$X", "自己" } },
                },
                Duration = "瞬时",
                FaqNote = "推进标志达到 2 个时强制触发：先牺牲本计划，再抓 X 张牌，X＝场上带锁定标志的角色与"
                        + "暗藏者张数（一张卡只算一次；锁定标志在角色/暗藏者上才算，地区/秘社上的不算）。"
                        + "**牺牲不依赖 X**：X＝0 时照样牺牲本计划，只是抓 0 张（`AllowZeroValue=true`）。",
            });
        }
    }
}
