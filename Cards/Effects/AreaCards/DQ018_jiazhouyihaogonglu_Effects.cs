using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ018 加州一号公路 —— 地区卡"持续"效果（本地区角色获得移动能力）。
    ///
    /// 卡文：持续：所有本地区的角色获得“行动，横置：移动至相邻地区。”的能力。
    ///
    /// 实现（批次3·2026-11-02，用户口径"补齐原语即可"）：
    ///  · `AreaWideGrants = true` ⇒ 该能力授予**本地区内的全部角色**（双方都在内，正面朝上）；
    ///    地区卡不在任何 Zone 里，故由 `EffectEngine.ReapplyGrantedAbilities` 的"地区卡分支"
    ///    （`ApplyAreaWideGrantedAbilities`）统一授予/收回，与 JC019 的运行期授予共用 `_grantedAbilities` 表
    ///    ⇒ 候选枚举（`ActivateEligibility`）、权威门禁（`ActivateAbility`）、收回全部自动一致。
    ///  · 授予的能力本身：`CharacterActivated`（行动）＋ `ActivateCondition = "横置本角色"`（横置的是**角色**）＋
    ///    `NeedsAreaTarget = true`（玩家选一个地区作为 `targetAreaId`）＋ `AreaTargetAdjacentOnly = true`
    ///    （候选只给**槽位 ±1** 的相邻地区，且不含自身所在地区）＋ 动作 `Move`（缺省目标＝`targetAreaId`）。
    /// </summary>
    public static class DQ018_jiazhouyihaogonglu_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ018_jiazhouyihaogonglu", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ018_A_AreaWideGrantedMoveAdjacent",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有本地区的角色获得『行动，横置：移动至相邻地区』的能力",
                AreaWideGrants = true,
                GrantedAbility = new EffectData
                {
                    EffectId = "DQ018_G_MoveToAdjacentArea",
                    Timing = EffectTiming.CharacterActivated,
                    ActivateWindow = "行动",
                    ActivateCondition = "横置本角色",     // 横置的是获得该能力的**角色**
                    Forced = false,
                    Condition = new EffectCondition { Predicate = "Always" },
                    // 卡文没有"目标角色"⇒ 卡目标为空；只选一个**目标地区**
                    Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                    NeedsAreaTarget = true,
                    AreaTargetAdjacentOnly = true,       // 只能移到槽位 ±1 的相邻地区
                    Actions = new Array<EffectAction>
                    {
                        // Move 缺省 `Args[0]=自身`、目的地＝`targetAreaId` ⇒ 把该角色移到所选相邻地区
                        new EffectAction { Verb = ActionVerb.Move },
                    },
                    Duration = "瞬时",
                    FaqNote = "行动，横置本角色：移动至相邻地区（相邻＝地区编号 ±1）。",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本地区内所有角色（含对手的）都可『行动，横置：移动至相邻地区』。",
            });
        }
    }
}
