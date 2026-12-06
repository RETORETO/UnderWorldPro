using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ040 鲜血（附属，状态，王座会，费用 1，蓝，血领域）。
    /// 卡文：结附于目标吸血鬼角色 持续：受此结附的角色获得+1防御力和［黑刀］。
    ///
    /// 实现严格对齐 XQ014_xianxue：
    ///  · 打出目标：`TargetKind.Character` + `TargetRestriction.CurrentSubCategory("吸血鬼")`（读当前子类别，不限地区/阵营）；
    ///  · 持续授予：`Scope = ZoneScope.AttachTarget` + `GrantToHost = true`；
    ///  · 双通道授予：`Attribute 防御 1` + `Icon 黑刀 1` + `Attribute 战斗 1`（图标与战力数值齐备）。
    /// </summary>
    public static class BQ040_xianxue_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ040_xianxue", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory, "吸血鬼"),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ040_1_GrantHostDefenseAndBlade",
                CardText = "持续：受此结附的角色获得+1防御力和［黑刀］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "受此结附的角色获得+1防御力和［黑刀］",
                GrantToHost = true,
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                FaqNote = "结附于目标吸血鬼角色（读实例当前子类别）；受此结附的角色获得 +1 防御力与［黑刀］（图标与战力双通道）。",
            });
        }
    }
}
