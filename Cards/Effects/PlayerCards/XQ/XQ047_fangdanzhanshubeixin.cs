using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ047 防弹战术背心 效果（附属卡，子类别 装备/防具，费用 1）。
    /// 卡文：**结附于目标角色　行动2：将防弹战术背心结附在**另一个**目标角色上。
    ///       持续：受此结附的角色获得 +1 防御力。**
    ///
    /// 实现：
    ///  · 打出目标＝角色（卡文「结附于目标角色」，不限地区/阵营）。
    ///  · 效果①「行动2」＝ `ActivateWindow="行动"`（限自己的行动步骤、堆叠为空）+ **`Cost = 2`**。
    ///    项目既有口径：卡文「行动N」的 N 就是费用（JC033「行动1」→ Cost=1、JC032 → Cost=2），
    ///    不是"行动次数"。
    ///  · 「**另一个**目标角色」＝ `TargetSpec.ExcludeAttachHost = true`（本批新增）：排除**当前结附宿主**。
    ///    注意不能用 `CanTargetSelf`——那个排的是"来源卡自身"（附属本身），而这里要排的是宿主角色；
    ///    对附属"重新结附到同一宿主"合法但零收益，放出来只会让玩家白付 2 费。
    ///  · 动作＝ `Attach{"目标"}`。本批同时把 `ActionVerb.Attach` 改造成支持**重新结附**：
    ///    先摘旧宿主的 `AttachedCards`，再走 `ZoneManager.AttachAndRegister`（先移动、再绑引用）。
    ///  · 效果② 持续 +1 防御（给宿主，`GrantToHost`）。
    /// </summary>
    public static class XQ047_fangdanzhanshubeixin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ047_fangdanzhanshubeixin", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
            };

            // ① 行动2：重新结附到**另一个**目标角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ047_1_ReattachToAnother",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",        // 「行动」＝自己的行动步骤、堆叠为空
                Cost = 2,                       // 「行动**2**」的 2 就是费用（不是次数）
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    ExcludeAttachHost = true,   // 「**另一个**目标角色」
                },
                Actions = new Array<EffectAction>
                {
                    // 【S06·2026-11-14·Q08】被重新结附的是**本卡**：目标角色锁不能替代本卡自己的身份锁。
                    new EffectAction { Verb = ActionVerb.Attach, Args = new Array<string> { "目标" }, RequireSourceVersionUnchanged = true },
                },
                Duration = "瞬时",
                FaqNote = "行动2：把本卡结附到另一个目标角色上（不能再选当前的宿主角色）。",
            });

            // ② 持续：受此结附的角色 +1 防御力
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ047_2_GrantHostDefense",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "受此结附的角色获得 +1 防御力",
                GrantToHost = true,
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                FaqNote = "受此结附的角色获得 +1 防御力。",
            });
        }
    }
}
