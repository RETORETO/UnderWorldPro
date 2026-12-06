using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ048 街头劫匪 效果（角色 / 人类·罪犯，`Cost = 1`）。
    /// 卡文：**持续：若本地区有其他本方罪犯角色，则街头劫匪获得［黑星］和+1防御力。**
    ///
    /// · 前提 ＝ 持续前提 `PrereqKind.AreaHasOtherFriendlySubCategory`（本批新增），`Param="罪犯"`：
    ///   判定＝来源控制者、同一地区、**排除自身**、`TargetKind.Character`、`HasSubCategory("罪犯")`。
    ///   为什么不能复用 `ScaleExpr`：那条是"按数量线性缩放"（有几个给几份），本卡是**布尔开关**
    ///   （有几个都只给 1 份），语义不同；
    /// · 授予 ＝ ［黑星］**两个通道都要写**：`Icon:黑星`（图标存在性/展示）＋ `Attribute:势力`（+1）；
    ///   只写 Icon 会"图标在、数值没加"（JC045 踩过）；
    /// · 「+1防御力」＝ `Attribute:防御`（恒为 1，不随数量叠加）；
    /// · 失效即撤销：持续前提不满足时 `ReevaluatePrereqs` 会按登记键精确撤销，不需要卡脚本做事。
    /// </summary>
    public static class JZ048_jietoujiefei_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ048_jietoujiefei", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ048_1_BlackStarIfOtherCrook",
                CardText = "持续：若本地区有其他本方罪犯角色，则街头劫匪获得［黑星］和+1防御力。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本地区有其他本方罪犯角色",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.AreaHasOtherFriendlySubCategory,
                    Param = "罪犯",
                },
                ContinuousEffect = "［黑星］和+1防御力",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "势力", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本地区只要还有另一个本方罪犯角色，就获得［黑星］（势力+1）与+1防御力；" +
                          "多个罪犯**不叠加**；另一个罪犯离场/翻面/易主后立刻失去。",
            });
        }
    }
}
