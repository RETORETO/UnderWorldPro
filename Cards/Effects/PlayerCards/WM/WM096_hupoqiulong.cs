using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM096 琥珀囚笼（附属 / 法器·空间 / 费用 3）。
    ///
    /// 卡文：**结附于目标角色
    ///        持续：受此结附的角色不能移动，不能参与调查、战斗和势力对抗，其行动能力不能发动。**
    ///
    /// 本批落地：①「结附于目标角色」；② 受结附者的四条禁止（2026-12-01）。
    ///
    /// 落地要点：卡文没有限定本方 ⇒ **不加** `TargetRestriction.Friendly`（敌方角色同样可以被结附，这正是一张锁人卡）；
    /// 也不加 `IncludeCovert`（暗藏者是背面信息，正常不能被指定为目标）。
    ///
    /// ② 的实现：新 `StaticKind.LockAttachedHost`（**由附属声明、锁的是宿主**，与 `CannotMoveWhileUnattached` 方向相反）
    ///   ＋ `EffectEngine.IsHostLocked(host)` 单一判据，四个消费点：
    ///     · 数值求和（`AreaStatsCalculator` 两处循环）⇒ 调查/战斗/势力贡献全部为 0；
    ///     · `CombatManager.ParticipatedInCombat` ⇒ 不算参战（杀伤/创伤/「参与对抗」类条件随之不成立）；
    ///     · `CardManager.MoveCardToArea` ⇒ 拒绝移动（机动/效果移动/置换唯一收口）；
    ///     · `ActivateEligibility.CheckActivateCore` ⇒ 行动能力不可发动（候选/投影/双击同解）。
    ///   四处读同一份判据，附属离场即解除（引用断开后 `AttachedCards` 里不再有它）。
    /// </summary>
    public static class WM096_hupoqiulong_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM096_hupoqiulong", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 结附于目标角色（不限阵营）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
            };

            // ② 持续：受此结附的角色四禁（不能移动 / 不能参与三项对抗 / 行动能力不能发动）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM096_2_LockAttachedHost",
                CardText = "持续：受此结附的角色不能移动，不能参与调查、战斗和势力对抗，其行动能力不能发动。",
                Timing = EffectTiming.Continuous,
                // 附属卡：本效果结附于角色时才生效（`AttachTarget`＝附属的默认生效区，显式写出来便于导出/审计）
                Scope = ZoneScope.AttachTarget,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.LockAttachedHost },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "锁的是**宿主**（不是本卡自己）：宿主不能移动、三项对抗贡献归零、行动能力不可发动。"
                        + "附属离场或本卡翻面/文本空白 ⇒ 四条禁止同时解除。",
            });
        }
    }
}
