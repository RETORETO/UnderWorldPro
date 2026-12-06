using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// 计划：新秩序（事务卡 / 策略·计划）。
    ///
    /// 卡文：
    ///   结附于本方秘社
    ///   【隐秘】秘密计划
    ///   可推进
    ///   强制触发：达成推进3时，牺牲计划：新秩序，将所有角色翻面为暗藏者。然后若有玩家在同一地区操控多个暗藏者，则将这些暗藏者洗混。
    ///
    /// 本文件承载**前置段**（结附落点／秘密计划／可推进）；「达成推进3时」见缺口清单：
    ///  · **缺推进标志放置的广播**——`TurnManager.AdvancePlan` 用 `CardInstance.AddCounter` 直接改字典，
    ///    没经过 `CardManager.AddCounter` ⇒ 不广播 `OnMarkerPlaced`，任何「达成推进N时」的触发都收不到。
    ///    机制侧改成走 `CardManager.AddCounter` 后，本条即可用
    ///    `OnMarkerPlaced` ＋ `EventCardMustBeSelf` ＋ 条件 `CardMarkerAtLeast{推进标志,3}` 落地。
    ///  · 动作侧本批已核过：`Latent`（群体，`MassMode.AllInArea` ＋ `AllAreas`，含已是暗藏者）＋ `ShuffleCovert{所有地区}`，与 DQ004 伦敦的赢取触发同构。
    ///
    /// 落地十问要点：
    ///  · 「秘密计划 / 可推进 / 【隐秘】前缀」全是**卡数据**字段（`SecretPlan` /
    ///    `SecretPlanNeedsCovertMark` / `CanAdvance`），分别由 `SecretPlanRule` 与 `TurnManager.AdvancePlan` 读取；
    ///    写进 `EffectDataList` 会完全失效。
    ///  · 「结附于本方秘社」＝打出目标 `TargetKind.Council` ＋ `Friendly`（与 WM063 同款）。
    /// </summary>
    public static class WM045_jihuaxinzhixu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM045_jihuaxinzhixu", Build);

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

            // ④ 强制触发：达成推进3时，牺牲本卡，将所有角色翻面为暗藏者，然后洗混
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM045_4_Advance3LatentAll",
                CardText = "强制触发：达成推进3时，牺牲计划：新秩序，将所有角色翻面为暗藏者。"
                         + "然后若有玩家在同一地区操控多个暗藏者，则将这些暗藏者洗混。",
                Timing = EffectTiming.OnMarkerPlaced,   // "达成推进N时"＝卡上有 N 个推进标志
                Forced = true,                           // 卡文写"强制触发"，无"你可以"
                Scope = ZoneScope.AttachTarget,          // 本卡是结附在秘社上的附属
                // ⚠ 条件用"卡上**至少有** N 个推进标志"，不判"本次放的是不是推进标志"：
                //    推进标志是唯一来源（`TurnManager.AdvancePlan`），且本条一旦达成即牺牲本卡离场
                //    ⇒ 不存在"别处触发把条件又凑满一次"的重复触发面。
                Condition = new EffectCondition
                {
                    Predicate = "CardMarkerAtLeast",
                    Param = "推进标志,3",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    IncludeCovert = true,            // "所有角色"含已是暗藏者（对它们翻面＝无操作）
                    MassMode = MassMode.AllInArea,
                    AllAreas = true,                 // 全场，不限本地区
                    MassSequential = true,           // 动作按顺序执行：牺牲一次、翻面逐张、洗混只一次
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    // 先牺牲本卡（卡文顺序）；未标 `MassInArea` ⇒ 顺序模式下**只执行一次**
                    new EffectAction { Verb = ActionVerb.Sacrifice },
                    new EffectAction { Verb = ActionVerb.Latent, MassInArea = true },
                    new EffectAction { Verb = ActionVerb.ShuffleCovert, Args = new Array<string> { "所有地区" } },
                },
                Duration = "瞬时",
                FaqNote = "推进标志达到 3 个时强制触发（不是可选）：先牺牲本计划，再把全场角色翻面为暗藏者，"
                        + "最后把同一地区内同一玩家的多个暗藏者洗混（打乱其身份次序）。",
            });
        }
    }
}
