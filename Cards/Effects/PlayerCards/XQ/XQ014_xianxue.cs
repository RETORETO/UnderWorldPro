using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ014 鲜血 效果（附属卡，子类别 状态，费用 1，蓝）。
    /// 卡文：**结附于目标吸血鬼角色　持续：受此结附的角色获得 +1 防御力和［黑刀］。**
    ///
    /// 实现：
    ///  · 打出目标＝**吸血鬼角色**（`CurrentSubCategory="吸血鬼"`：卡文写"吸血鬼角色"，按项目口径
    ///    「卡文写『吸血鬼』一律读**实例当前**子类别」——被初拥改写成的吸血鬼也算，与 `NotCurrentSubCategory` 同源）。
    ///    不限地区/阵营（卡文没写）。
    ///  · 持续授予＝**给宿主**：`Scope = ZoneScope.AttachTarget` + `GrantToHost = true`
    ///    （与 JC028 形态「鲜血」完全同款——同一张卡的另一形态）。
    ///  · 「+1 防御力和［黑刀］」**两条通道都要写**：`Attribute 防御 1` 管数值、
    ///    `Icon 黑刀` 管图标；只写 `Attribute 战斗` 会让"具有［黑刀］图标"类判定（`HasAbilityIcon`）漏判
    ///    （JC028 的注释里记过同一个坑）。
    /// </summary>
    public static class XQ014_xianxue_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ014_xianxue", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory, "吸血鬼"),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ014_A_GrantHostDefenseAndBlade",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "受此结附的角色获得 +1 防御力和［黑刀］",
                GrantToHost = true,
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                FaqNote = "结附于目标吸血鬼角色；受此结附的角色获得 +1 防御力与［黑刀］（图标 + 数值两条通道都写）。",
            });
        }
    }
}
