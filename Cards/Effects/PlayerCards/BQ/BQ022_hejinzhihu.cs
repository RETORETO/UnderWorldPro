using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ022 合金指虎（附属 / 装备·武器 / 猎魔人 / 费用 1 / 颜色 3）。
    /// 卡文：**结附于目标人类或吸血鬼角色
    ///        回收（当受此结附的角色离场时，将该附属移回你的手中）
    ///        持续：受此结附的角色获得［黑刀］。**
    ///
    /// 实现要点：
    ///  · 打出目标：`TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory, "人类|吸血鬼")`
    ///    （读实例当前子类别，`TargetValidity.MatchesAnySegment` 按 `|` 做 OR；卡文未写本方，可结附敌我双方的人类或吸血鬼角色）。
    ///  ① 回收（C-S4，严格对齐 CQ038 / BQ110 + A13 裁定）：
    ///     `Timing = OnCardLeft` ＋ `Scope = ZoneScope.AttachTarget` ＋ `EventCardIsAttachHost = true`，
    ///     动作 `MoveToZone{"自身","手牌"}`。
    ///     ⚠ 切勿另挂 `OnCardDied` 副本：A13 后死亡同样广播 `OnCardLeft`，覆盖死亡／潜伏翻背／回手／回牌库／进计分区，
    ///       多挂会在宿主死亡时回手两次。
    ///  ② 持续授予宿主（双通道）：
    ///     `GrantToHost = true` ＋ `Scope = ZoneScope.AttachTarget`，
    ///     授予 `Icon:黑刀`（1）＋ `Attribute:战斗`（1），离场自动撤销。
    /// </summary>
    public static class BQ022_hejinzhihu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ022_hejinzhihu", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附于目标人类或吸血鬼角色（读实例当前子类别，OR 语义）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory, "人类|吸血鬼"),
            };

            // ① 回收：受此结附的角色离场（含死亡／潜伏／非死亡离场）→ 本附属移回拥有者手牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ022_1_RecycleOnHostLeave",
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
                FaqNote = "按 C-S4 / A13 裁定，`OnCardLeft` 已完整覆盖死亡、潜伏翻背、回手、回牌库、进计分区等所有离场路径，不重复挂 `OnCardDied`。",
            });

            // ② 持续：受此结附的角色获得［黑刀］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ022_2_GrantHostBlade",
                CardText = "持续：受此结附的角色获得［黑刀］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                GrantToHost = true,
                ContinuousEffect = "受此结附的角色获得［黑刀］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "授予落在结附宿主角色上（图标与战斗属性双通道）；宿主离场或本附属离场时随持续登记撤销。",
            });
        }
    }
}
