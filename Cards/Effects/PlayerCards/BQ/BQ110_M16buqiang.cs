using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ110 M16步枪（附属 / 装备·武器 / 费用 2 / 中立）。
    /// 卡文：**结附于目标角色
    ///        回收（当受此结附的角色离场时，将该附属移回你的手中）
    ///        持续：受此结附的角色获得［黑刀］［白星］和创伤1。**
    ///
    /// 实现要点：
    ///  · 打出目标：`TargetRule.Make(TargetKind.Character)`（卡文未写本方，可结附任意角色）。
    ///  ① 回收（严格对照 CQ038 + A13 裁定）：
    ///     `Timing = OnCardLeft` ＋ `Scope = ZoneScope.AttachTarget` ＋ `EventCardIsAttachHost = true`，
    ///     动作 `MoveToZone{"自身","手牌"}`。
    ///     ⚠ 切勿另挂 `OnCardDied` 副本：A13 后死亡同样广播 `OnCardLeft`，覆盖死亡／潜伏翻背／回手／回牌库／进计分区，
    ///       多挂会在宿主死亡时回手两次。
    ///  ② 持续授予宿主（对照 CQ038 / CQ015 / JC084）：
    ///     `GrantToHost = true` ＋ `Scope = ZoneScope.AttachTarget`，
    ///     双通道授予［黑刀］（`Icon:黑刀` + `Attribute:战斗`）、［白星］（`Icon:白星` + `Attribute:先手势力`）
    ///     以及 `Attribute:创伤` ×1。
    /// </summary>
    public static class BQ110_M16buqiang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ110_M16buqiang", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附于目标角色
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
            };

            // ① 回收：受此结附的角色离场（含死亡／潜伏／非死亡离场）→ 本附属移回拥有者手牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ110_1_RecycleOnHostLeave",
                CardText = "回收（当受此结附的角色离场时，将该附属移回你的手中）",
                Timing = EffectTiming.OnCardLeft,
                Scope = ZoneScope.AttachTarget,
                EventCardIsAttachHost = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "自身", "手牌" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "按 A13 裁定，`OnCardLeft` 已完整覆盖死亡、潜伏翻背、回手、回牌库、进计分区等所有离场路径，不重复挂 `OnCardDied`。",
            });

            // ② 持续：受此结附的角色获得［黑刀］［白星］和创伤1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ110_2_GrantHostBladeWhiteStarTrauma1",
                CardText = "持续：受此结附的角色获得［黑刀］［白星］和创伤1。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                GrantToHost = true,
                ContinuousEffect = "受此结附的角色获得［黑刀］［白星］和创伤1",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "白星", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "先手势力", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "创伤", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "授予落在结附宿主角色上（非本附属自身）；宿主离场或本附属离场时随持续登记撤销。",
            });
        }
    }
}
