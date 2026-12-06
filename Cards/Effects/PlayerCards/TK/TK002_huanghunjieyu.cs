using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK002 黄昏界域 效果（**指示物附属** `CategoryFlag = 36` ＝ Token|Attachment，`Cost = -1`，防御 -1 不承伤）。
    /// 卡文：**结附于目标地区　持续：受此结附的地区额外具有黄昏和异界类别。**
    ///
    /// 两段：
    ///  ① 「结附于目标地区」＝ `TargetRules = [TargetRule.Make(TargetKind.Area)]`
    ///     （附属必须显式声明，否则拖不出去；同 XQ025/LC010 的既有坑）。
    ///  ② 「受此结附的地区额外具有黄昏和异界类别」＝ `Continuous` ＋ `GrantToHost=true`
    ///     ＋ 两条 `EffectGrant{Kind="SubCategory"}`。
    ///
    /// ⚠ 落点：结附于**地区**的附属 `AttachedTo == null`、`ZoneDetailId` ＝地区 UID，
    /// 旧版 `ResolveGrantTarget` 只认 `AttachedTo` ⇒ 授予被判"无宿主"整段丢弃。
    /// 本卡是 **NP37-A** 的落地消费者（`EffectEngine.ResolveGrantTarget` 已加地区分支，
    /// 撤销侧同步收口到 `ResolveContinuousTarget`）。读取侧早就支持：`AreaManager.AreaHasSubCategory`
    /// 先认实例授予（`CardInstance.HasSubCategory`），再回落到地区模板。
    ///
    /// ⚠ 两个类别写在**同一条效果的两条 Grant** 里：一份登记、一次撤销，不会出现"掉一个留一个"。
    /// </summary>
    public static class TK002_huanghunjieyu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("TK002_huanghunjieyu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 结附于地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // ② 持续：授予**所结附的地区实例**两个子类别
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "TK002_1_GrantAreaSubCategories",
                CardText = "持续：受此结附的地区额外具有黄昏和异界类别。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                GrantToHost = true,
                ContinuousEffect = "受此结附的地区额外具有黄昏和异界类别",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "SubCategory", Value = "黄昏", Amount = 1 },
                    new EffectGrant { Kind = "SubCategory", Value = "异界", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "授予的是**地区实例**（不是地区的印刷数据）：附属离场/被封印/地区被毁都会撤销。" +
                          "依赖地区子类别的前提（如 LC011「若位于黄昏地区则获得屏障」）会随之成立/失效。",
            });
        }
    }
}
