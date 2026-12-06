using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG036 保留地猎人 效果（角色，费用 2；人类/猎手；无组织；防御 1、势力 1）。
    /// 卡文：**隐秘：+1（数据）　公开　非资产　持续：若位于荒野、山脉或已毁灭的地区，则保留地猎人获得［黑眼］。**
    ///
    /// 三条（"隐秘：+1"是数据 `SecretValue`，不是效果）：
    ///  ① 公开（`KeywordEffects.Public`，手牌期即生效）；
    ///  ② 非资产（`KeywordEffects.NonAsset`，手牌期即生效）；
    ///  ③ 持续：所在地区是**荒野 / 山脉 / 已毁灭**之一 ⇒ 获得［黑眼］（图标 ＋ 调查 +1）。
    ///     · 三个判据是**一条**卡文（"荒野、山脉或已毁灭"），必须用 `PrereqSpec.AnyOf` 组合——
    ///       拆成三条效果会让"既在荒野又已毁灭"时**叠两个黑眼**；
    ///     · `AnyOf` 的子前提各走原有判据：`AreaHasSubCategory("荒野")` / `AreaHasSubCategory("山脉")` /
    ///       `SelfAreaDestroyed`（毁灭标志唯一收口 `AreaManager.IsAreaDestroyed`）；
    ///     · 图标与属性成对写（先例 JZ032：`Icon` ＋ `Attribute`），黑眼＝调查。
    /// </summary>
    public static class XG036_baoliudilieren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG036_baoliudilieren", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开
            var pub = KeywordEffects.Public();
            pub.EffectId = "XG036_1_Public";
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ② 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "XG036_2_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ③ 荒野 / 山脉 / 已毁灭 ⇒［黑眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG036_3_BlackEyeInWildMountainRuined",
                CardText = "持续：若位于荒野、山脉或已毁灭的地区，则保留地猎人获得［黑眼］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "所在地区是荒野/山脉/已毁灭之一",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    AnyOf = new Array<ContinuousPrereqSpec>
                    {
                        new ContinuousPrereqSpec { Kind = PrereqKind.AreaHasSubCategory, Param = "荒野" },
                        new ContinuousPrereqSpec { Kind = PrereqKind.AreaHasSubCategory, Param = "山脉" },
                        new ContinuousPrereqSpec { Kind = PrereqKind.SelfAreaDestroyed },
                    },
                },
                ContinuousEffect = "［黑眼］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "荒野、山脉、已毁灭三者取「或」：满足任一条即获得一个［黑眼］"
                        + "（同时满足两条也只给一个——是一条效果的「或」，不是三条效果叠加）。",
            });
        }
    }
}
