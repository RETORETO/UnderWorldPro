using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// 十问及裁定见 JZ卡片制作批2；保留原有关键词和独立效果。
    /// </summary>
    public static class JZ018_dongjiangjun_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ018_dongjiangjun", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ018_4_CouncilLegality", Timing = EffectTiming.Continuous,
                CardText = "持续：若你的秘社不是凛冬王廷，牺牲冬将军。",
                SacrificeUnlessCouncilName = "凛冬王廷", Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> {  },
            });

            // ---- ① 屏障 ----
            var barrier = KeywordEffects.Barrier();
            barrier.EffectId = "JZ018_A_Barrier";
            data.EffectDataList.Add(barrier);

            // ---- ② 机动 ----
            var maneuver = KeywordEffects.Maneuver();
            maneuver.EffectId = "JZ018_B_Maneuver";
            data.EffectDataList.Add(maneuver);

            // ---- ⑤-a 持续：防御力等于本方仙灵角色数量 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ018_5a_DefenseEqualsFairyCount",
                CardText = "持续：冬将军的防御力等于本方仙灵角色数量。",
                Timing = EffectTiming.Static,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect
                    {
                        Kind = StaticKind.DefenseSetByDynamic,
                        // 七段写法（不是六段）：旧六段走 `CountZone`，只用 `IsHidden` 过滤 ⇒ **暗藏者会被算成角色**
                        // （2026-11-27 实测：本方"1 正面仙灵 + 1 暗藏仙灵 + 1 外地区仙灵" 得 3）。卡文「本方仙灵**角色**」
                        // 按项目口径不含暗藏者（`ScopedZoneCountRule` 的注释与 JZ069 用例同款）。范围写「全部」：
                        // 卡文没有「本地区」，外地区的本方仙灵同样计入。
                        Param = "计数:区域:争夺区:角色:自己:仙灵:全部",
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "瞬时",
                FaqNote = "本方没有仙灵角色时防御力就是 0（不是\"无防御\"）；仙灵进出场/被授予或失去【仙灵】时实时重算。",
            });

            // ---- ⑤-b 持续：每操控一个仙灵角色获得［黑刀］［黑星］ ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ018_5b_BladeAndStarPerFairy",
                CardText = "你每操控一个仙灵角色，冬将军就获得［黑刀］［黑星］。",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "本方每操控一个仙灵角色获得一个黑刀一个黑星",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    ScaleExpr = "计数:区域:争夺区:角色:自己:仙灵:全部",
                },
                ContinuousEffect = "本方每操控一个仙灵角色，冬将军就获得［黑刀］［黑星］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    // 黑刀＝战力（Attribute:战斗），黑星＝势力（Attribute:势力）；
                    // `Icon` 只管"图标存在性/卡面展示"，**数值**必须另走 `Attribute`（JC045 实测踩过：只写 Icon 数值恒 0）。
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "势力", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "黑刀数＝黑星数＝本方争夺区的仙灵角色数；仙灵进场/离场/类别变化时实时重算（缩放由 N 施加）。",
            });
        }
    }
}
