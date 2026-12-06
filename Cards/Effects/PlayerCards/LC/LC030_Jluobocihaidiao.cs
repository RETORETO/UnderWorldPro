using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC030 J·罗伯茨，"海雕" 效果（角色，费用 4，战力 1，防 2）。
    /// 卡文：**护卫2 持续：每有一个武器附属结附于其上，J·罗伯茨就获得［黑刀］和1防御力。**
    ///
    /// 实现：
    ///  · 「护卫2」＝ `KeywordEffects.Guard(2)`（属性通道，与 LC 战斗伤害分配窗口联动）。
    ///  · 「每有一个武器附属…获得…」＝ **按计数缩放的持续授予**（JC045/JC109 同款）：
    ///    `PrereqSpec.ScaleExpr = "计数:结附附属:武器:自身"` ⇒ 授予量 ×N（N＝其上武器附属数）；
    ///    **本次新增**该计数表达式（`EffectValueResolver.CountAttachedSub`）——
    ///    子类别判定走 `HasSubCategory`（含形态/持续改写后的**有效**类别），不是模板印刷值。
    ///  · ［黑刀］**两条通道都写**：`Icon:黑刀`（存在性/展示）＋ `Attribute:战斗`（数值，黑刀＝+1 战力）。
    ///    「1 防御力」是**纯数值**，只走 `Attribute:防御`（防御不是图标；`Counters` 标志也不参与防御计算）。
    ///
    /// ⚠ ScaleExpr 计数为 0 时**不授予**（`GetPrereqScale` 线性计量口径：N&gt;0 即成立）——
    ///    正好对应"没有武器就不加成"。
    /// </summary>
    public static class LC030_Jluobocihaidiao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC030_Jluobocihaidiao", Build);

        private static void Build(PlayerCardData data)
        {
            var guard = KeywordEffects.Guard(2);
            guard.EffectId = "LC030_1_Guard2";
            data.EffectDataList.Add(guard);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC030_2_BlackBladeAndDefensePerWeapon",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "其上每有一个武器附属获得［黑刀］和 1 防御力",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    ScaleExpr = "计数:结附附属:武器:自身",
                },
                ContinuousEffect = "每有一个武器附属结附于其上，J·罗伯茨就获得［黑刀］和 1 防御力",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                CardText = "持续：每有一个武器附属结附于其上，J·罗伯茨就获得［黑刀］和1防御力。",
                FaqNote = "武器附属数量变化时实时重算；无武器附属则无加成。",
            });
        }
    }
}
